// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine;
using System.Text.RegularExpressions;
using Microsoft.DotNet.Cli;
using Microsoft.DotNet.Cli.CommandLine;
using Microsoft.DotNet.Cli.Commands.Build;
using Microsoft.DotNet.Cli.Commands.Run;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Extensions;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.NET.TestFramework.Utilities;

namespace Microsoft.DotNet.Cli.Tests;

/// <summary>
///  Tests for the AOT-compiled CLI parser (the #if CLI_AOT path in Parser.cs).
///  Validates that --version, --info, --help, root completion, default usage, and
///  build-free test-module orchestration are served entirely
///  from AOT, that the full command surface now parses (matching the managed CLI),
///  and that commands which require the managed CLI report this via
///  <see cref="CommandNotAvailableInAotException"/> so the bridge can fall back.
/// </summary>
[TestClass]
[ResourceLock(nameof(Reporter))]
[ResourceLock(WellKnownResources.Console)]
public partial class AotParserTests
{
    private static Exception? RecordException(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    [TestMethod]
    public void ParseVersion_HasNoErrors()
    {
        var result = Parser.Parse(["--version"]);
        Assert.IsEmpty(result.Errors);
    }

    [TestMethod]
    public void ParseInfo_HasNoErrors()
    {
        var result = Parser.Parse(["--info"]);
        Assert.IsEmpty(result.Errors);
    }

    [TestMethod]
    public void ParseNoArgs_HasNoErrors()
    {
        var result = Parser.Parse([]);
        Assert.IsEmpty(result.Errors);
    }

    [TestMethod]
    public void ParseKnownCommand_HasNoErrors()
    {
        // The AOT parser now builds the full command tree, so real commands like `build`
        // parse cleanly (they no longer surface as unknown). Execution still falls back.
        var result = Parser.Parse(["build"]);
        Assert.IsEmpty(result.Errors);
    }

    [TestMethod]
    public void ParseGenericCommandHelp_UsesMinimalTreeWithFullParserParityForAllInProcessCommands()
    {
        HashSet<string> excludedCommands = ["new", "test", "completions", "package"];
        HashSet<string> externalHelpCommands = ["msbuild", "nuget", "vstest", "format", "fsi"];
        HashSet<string> rootCommandNames = Parser.RootCommand.Subcommands.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.IsTrue(excludedCommands.IsSubsetOf(rootCommandNames));
        Assert.IsTrue(externalHelpCommands.IsSubsetOf(rootCommandNames));

        foreach (System.CommandLine.Command command in Parser.RootCommand.Subcommands)
        {
            if (excludedCommands.Contains(command.Name) || externalHelpCommands.Contains(command.Name))
            {
                continue;
            }

            foreach (string token in (string[])[command.Name, .. command.Aliases])
            {
                AssertMinimalTreeWithFullParserParity([token, "--help"], token);
            }
        }
    }

    [TestMethod]
    [DataRow("build -h")]
    [DataRow("build /h")]
    [DataRow("build --help")]
    [DataRow("build -?")]
    [DataRow("build /?")]
    public void ParseGenericCommandHelp_UsesMinimalTreeWithFullParserParity(string commandLine)
        => AssertMinimalTreeWithFullParserParity(commandLine.Split(' '), commandLine);

    private static void AssertMinimalTreeWithFullParserParity(string[] args, string context)
    {
        Assert.IsTrue(Parser.TryParseGenericCommandHelp(args, out ParseResult? minimalResult), context);
        Assert.HasCount(1, minimalResult.RootCommandResult.Command.Subcommands, context);

        (int minimalExitCode, string minimalOutput, string minimalError) = InvokeWithCapture(minimalResult);
        (int fullExitCode, string fullOutput, string fullError) = InvokeWithCapture(Parser.Parse(args));

        Assert.AreEqual(fullExitCode, minimalExitCode, context);
        Assert.AreEqual(fullOutput, minimalOutput, context);
        Assert.AreEqual(fullError, minimalError, context);
    }

    [TestMethod]
    [DataRow(null, "dotnet")]
    [DataRow("", "dotnet")]
    [DataRow("custom-host", "custom-host")]
    [DoNotParallelize] // AppContext is shared with all parser tests.
    public void ParseGenericCommandHelp_InitializesExecutableName(string? configuredName, string expectedName)
    {
        const string key = "System.CommandLine.ExecutableName";
        object? originalName = AppContext.GetData(key);
        try
        {
            AppContext.SetData(key, configuredName);

            Assert.IsTrue(Parser.TryParseGenericCommandHelp(["help", "--help"], out _));
            Assert.AreEqual(expectedName, AppContext.GetData(key) as string);
        }
        finally
        {
            AppContext.SetData(key, originalName);
        }
    }

    [TestMethod]
    [DataRow("new --help")]
    [DataRow("new create --help")]
    [DataRow("test --help")]
    [DataRow("completions --help")]
    [DataRow("package --help")]
    [DataRow("package -?")]
    public void ParseGenericCommandHelp_RejectsDynamicHelp(string commandLine)
    {
        Assert.IsFalse(Parser.TryParseGenericCommandHelp(commandLine.Split(' '), out ParseResult? parseResult));
        Assert.IsNull(parseResult);
    }

    [TestMethod]
    public void ParseGenericCommandHelp_CoversEveryEligibleTopLevelCommandAndAlias()
    {
        HashSet<string> excludedCommands = ["new", "test", "completions", "package"];
        HashSet<string> rootCommandNames = Parser.RootCommand.Subcommands.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.IsTrue(excludedCommands.IsSubsetOf(rootCommandNames));

        foreach (System.CommandLine.Command command in Parser.RootCommand.Subcommands)
        {
            bool expected = !excludedCommands.Contains(command.Name);

            foreach (string token in (string[])[command.Name, .. command.Aliases])
            {
                Assert.AreEqual(
                    expected,
                    Parser.TryParseGenericCommandHelp([token, "--help"], out ParseResult? parseResult),
                    token);

                if (expected)
                {
                    Assert.IsNotNull(parseResult, token);
                    Assert.HasCount(1, parseResult.RootCommandResult.Command.Subcommands, token);
                }
                else
                {
                    Assert.IsNull(parseResult, token);
                }
            }
        }
    }

    [TestMethod]
    public void ParseSdkCheck_HasNoErrors()
    {
        // `sdk check` is AOT-capable, so it parses cleanly from the shared command tree.
        var result = Parser.Parse(["sdk", "check"]);
        Assert.IsEmpty(result.Errors);
    }

    /// <summary>Verifies that an existing C# file is detected as an implicit file-based application.</summary>
    [TestMethod]
    public void DetectFileBasedApp_WhenFirstArgIsCSharpFile()
    {
        // `dotnet app.cs` is an implicit file-based app invocation. The AOT parser only sees the
        // path as an unmatched root argument, so the shared detection (reused from the managed CLI)
        // identifies it for external resolution and the narrow native run gate.
        var csFile = Path.Combine(Path.GetTempPath(), $"aot-filebased-{Guid.NewGuid():N}.cs");
        File.WriteAllText(csFile, "Console.WriteLine(\"hi\");");
        try
        {
            var result = Parser.Parse([csFile]);
            Assert.IsEmpty(result.Errors);
            Assert.IsNotNull(result.GetFileBasedAppEntryPointToken());
        }
        finally
        {
            File.Delete(csFile);
        }
    }

    /// <summary>Verifies that shorthand reparsing preserves run options, environment variables, and application arguments.</summary>
    [TestMethod]
    public void ParseFileBasedAppAsRunPreservesOptionsAndApplicationArguments()
    {
        string path = Path.Combine(Path.GetTempPath(), $"aot-filebased-{Guid.NewGuid():N}.cs");
        File.WriteAllText(path, "Console.WriteLine(42);");
        try
        {
            ParseResult? runParseResult = Parser.Parse([
                path,
                "--no-build",
                "--no-launch-profile",
                "-e", "TEST_SHORTHAND=value",
                "--", "arg one", "--flag",
            ]).TryParseFileBasedAppAsRun();

            Assert.IsNotNull(runParseResult);
            var definition = (RunCommandDefinition)runParseResult.CommandResult.Command;
            Assert.AreEqual(path, runParseResult.GetValue(definition.FileOption));
            Assert.IsTrue(runParseResult.HasOption(definition.NoBuildOption));
            Assert.IsTrue(runParseResult.HasOption(definition.NoLaunchProfileOption));
            IReadOnlyDictionary<string, string>? environmentVariables = runParseResult.GetValue(definition.EnvOption);
            Assert.IsNotNull(environmentVariables);
            Assert.AreEqual("value", environmentVariables["TEST_SHORTHAND"]);
            Assert.AreSequenceEqual(["arg one", "--flag"], runParseResult.GetValue(definition.ApplicationArguments));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Verifies that a built-in command is not treated as a file-based application.</summary>
    [TestMethod]
    public void DoesNotDetectFileBasedApp_ForBuiltInCommand()
    {
        var result = Parser.Parse(["build"]);
        Assert.IsNull(result.GetFileBasedAppEntryPointToken());
    }

    /// <summary>Verifies that a nonexistent C# path is not treated as a file-based application.</summary>
    [TestMethod]
    public void DoesNotDetectFileBasedApp_ForNonExistentFile()
    {
        // IsValidEntryPointPath requires the file to exist, so a bogus *.cs argument is not
        // treated as a file-based app (it would resolve as an external `dotnet-<name>` command).
        var result = Parser.Parse([$"does-not-exist-{Guid.NewGuid():N}.cs"]);
        Assert.IsNull(result.GetFileBasedAppEntryPointToken());
    }

    [TestMethod]
    [DataRow("ef")]                                  // external command: dotnet-ef
    [DataRow("does-not-exist-command")]              // unknown external command
    public void DetectExternalCommand_RequiresManagedResolution(string command)
    {
        // `dotnet <external>` doesn't match a built-in command, so it lands on the root's hidden
        // subcommand argument and must be deferred to the managed CLI's external command resolution
        // rather than executed by the AOT root usage action.
        var result = Parser.Parse([command]);
        Assert.IsEmpty(result.Errors);
        Assert.IsTrue(result.RequiresManagedCommandResolution());
    }

    [TestMethod]
    [DataRow("")]                                    // `dotnet` (usage)
    [DataRow("--version")]
    [DataRow("--info")]
    public void RootInvocations_DoNotRequireManagedResolution(string arg)
    {
        // Bare `dotnet`, `--version`, `--info`, etc. are handled entirely in AOT.
        string[] args = arg.Length == 0 ? [] : [arg];
        var result = Parser.Parse(args);
        Assert.IsFalse(result.RequiresManagedCommandResolution());
    }

    [TestMethod]
    public void ParseHostHandledOption_HasNoErrors()
    {
        // --list-sdks / --list-runtimes are host-handled options defined on the root command
        // so they appear in help and parse without error. The host resolves them before AOT.
        Assert.IsEmpty(Parser.Parse(["--list-sdks"]).Errors);
        Assert.IsEmpty(Parser.Parse(["--list-runtimes"]).Errors);
    }

    [TestMethod]
    public void ParseUnknownToken_IsToleratedForExternalCommandForwarding()
    {
        // The dotnet root command is intentionally tolerant of unknown tokens so that
        // `dotnet foo` can be forwarded to an external `dotnet-foo` command. Unknown tokens
        // therefore do not produce parse errors; they are resolved by the managed CLI on fallback.
        var result = Parser.Parse(["--this-option-does-not-exist"]);
        Assert.IsEmpty(result.Errors);
    }

    [TestMethod]
    public void InvokeKnownCommand_FallsBackToManaged()
    {
        // Commands that cannot run in AOT must signal a managed fallback rather than execute.
        var result = Parser.Parse(["build"]);
        Assert.IsEmpty(result.Errors);
        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    public void InvokeBareSdk_RendersHelpFromAot()
    {
        // `dotnet sdk` with no subcommand renders its missing-command error and help entirely
        // from AOT (no managed fallback), matching the managed CLI behavior.
        var (exitCode, stdout, stderr) = InvokeWithCapture(["sdk"]);

        Assert.AreEqual(1, exitCode);
        stdout.Should().Contain("check");
        stderr.Should().NotBeNullOrWhiteSpace("Expected a missing-command error on stderr");
    }

    [TestMethod]
    public void InvokeBareSln_RendersHelpFromAot()
    {
        // `dotnet sln` with no subcommand renders its missing-command error and help entirely
        // from AOT (no managed fallback). Only `sln add` falls back to the managed CLI.
        var (exitCode, stdout, stderr) = InvokeWithCapture(["sln"]);

        Assert.AreEqual(1, exitCode);
        stdout.Should().Contain("list");
        stderr.Should().NotBeNullOrWhiteSpace("Expected a missing-command error on stderr");
    }

    [TestMethod]
    public void InvokeSdkCheckHelp_RendersFromAotWithoutFallback()
    {
        // `sdk check` is wired to its real AOT implementation (not the managed fallback), so its
        // help renders entirely from AOT and must not request a managed fallback.
        var result = Parser.Parse(["sdk", "check", "--help"]);
        var exception = RecordException(() => Parser.Invoke(result));

        Assert.IsNull(exception);
    }

    [TestMethod]
    public void InvokeRootHelp_RendersUsageFromAot()
    {
        var (exitCode, stdout, _) = InvokeWithCapture(["--help"]);

        Assert.AreEqual(0, exitCode);
        stdout.Should().Contain("dotnet");
        stdout.Should().Contain("build");
    }

    [TestMethod]
    public void InvokeCommandHelp_RendersFromAotWithoutFallback()
    {
        // Help for a definition-backed command (one that does not shell out to an external
        // tool) renders entirely from AOT and must not request a managed fallback.
        var result = Parser.Parse(["build", "--help"]);
        var exception = RecordException(() => Parser.Invoke(result));

        Assert.IsNull(exception);
    }

    [TestMethod]
    public void InvokeBuildHelp_ShowsPropertyOptionWithoutFallback()
    {
        var (exitCode, stdout, stderr) = InvokeWithCapture(["build", "--help"]);

        Assert.AreEqual(0, exitCode);
        Assert.IsEmpty(stderr);
        stdout.Should().Contain($"-p, -property <{CommandDefinitionStrings.PropertyArgumentName}>");
        Regex.Replace(stdout, @"\s+", " ").Should().Contain(CommandDefinitionStrings.PropertyOptionDescription);
        stdout.Should().NotContain("--restoreProperty");
        stdout.Should().NotContain("--getProperty");
        stdout.Should().NotContain("--source");
    }

    [TestMethod]
    [DataRow("--property")]
    [DataRow("-property")]
    [DataRow("/property")]
    [DataRow("/p")]
    [DataRow("-p")]
    [DataRow("--p")]
    public void ParseBuildPropertyAliases_PreservesMultipleProperties(string alias)
    {
        var result = Parser.Parse(
            ["build", alias, "First=original;Second=two", $"{alias}:First=updated", "project.csproj"]);

        Assert.IsEmpty(result.Errors);
        var definition = (BuildCommandDefinition)result.CommandResult.Command;
        var properties = result.GetValue(definition.ImplicitRestoreOptions.PropertiesOption);
        Assert.IsNotNull(properties);
        Assert.HasCount(2, properties);
        Assert.AreEqual("updated", properties["First"]);
        Assert.AreEqual("two", properties["Second"]);
        Assert.AreSequenceEqual(["project.csproj"], result.GetValue(definition.SlnOrProjectOrFileArgument));
        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    [DataRow("reference", "Add, remove, or list ProjectReferences for a .NET project.")]
    [DataRow("reference add", "Add a project-to-project reference to the project.")]
    [DataRow("reference list", "List all project-to-project references of the project.")]
    [DataRow("reference remove", "Remove a project-to-project reference from the project.")]
    public void InvokeReferenceHelp_RendersCommandDescriptionFromAotWithoutFallback(string commandLine, string description)
    {
        var (exitCode, stdout, stderr) = InvokeWithCapture([.. commandLine.Split(' '), "--help"]);

        Assert.AreEqual(0, exitCode);
        stdout.Should().ContainVisuallySameFragmentIfNotLocalized(
            $"Description:{Environment.NewLine}  {description}");
        stderr.Should().BeEmpty();
    }

    /// <summary>Verifies that run help renders directly from the Native AOT command tree.</summary>
    [TestMethod]
    public void InvokeRunHelp_RendersFromAotWithoutFallback()
    {
        var result = Parser.Parse(["run", "--help"]);
        var exception = RecordException(() => Parser.Invoke(result));

        Assert.IsNull(exception);
    }

    /// <summary>Verifies that unsupported run options retain managed fallback.</summary>
    [TestMethod]
    public void InvokeUnsupportedRunShape_FallsBackToManaged()
    {
        var result = Parser.Parse([
            "run",
            "--file", "Program.cs",
            "--no-build",
            "--no-launch-profile",
            "--configuration", "Release",
        ]);

        Assert.IsEmpty(result.Errors);
        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    [DataRow("new")]
    [DataRow("new --help")]
    [DataRow("new console --help")]
    [DataRow("new list --help")]
    [DataRow("new install --help")]
    public void InvokeNewHelp_FallsBackToManaged(string commandLine)
    {
        // The managed CLI replaces `new` with a template-engine-backed command whose help is
        // generated dynamically (template short-name/args usage line, Arguments section, per-template
        // options). The AOT definition has no static equivalent, so help for the `new` subtree must
        // defer to the managed CLI rather than render the incomplete static help.
        var result = Parser.Parse(commandLine.Split(' '));
        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    [DataRow("test")]
    [DataRow("test --help")]
    public void InvokeTestHelp_FallsBackToManaged(string commandLine)
    {
        // In Microsoft.Testing.Platform mode the managed CLI builds the test project and forwards
        // `--help` to the test application, which contributes the "Extension Options:" section and
        // per-extension options. The AOT definition cannot reproduce that, so help for the `test`
        // subtree must defer to the managed CLI. (Bare `test` also requires MSBuild and falls back.)
        var result = Parser.Parse(commandLine.Split(' '));
        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    [DataRow("package --help")]
    [DataRow("package update --help")]
    [DataRow("package add --help")]
    public void InvokePackageHelp_FallsBackToManaged(string commandLine)
    {
        // The managed CLI adds NuGet-contributed `package` subcommands (e.g. `package update`) that are
        // absent from the static AOT tree. Requesting help suppresses the unknown-subcommand parse
        // error, so help for the `package` subtree must defer to the managed CLI to list and describe them.
        var result = Parser.Parse(commandLine.Split(' '));
        Assert.IsEmpty(result.Errors);
        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    public void ParseNuGetWhyHelp_ResolvesToWhyStubForForwarding()
    {
        // The static `why` stub gives AOT the same command identity as the managed CLI. Help for anything
        // in the `nuget` tree is still forwarded to the NuGet CLI, so the stub only has to preserve tokens.
        var result = Parser.Parse(["nuget", "why", "--help"]);

        Assert.IsEmpty(result.Errors);
        Assert.AreSame(Parser.RootCommand.NuGetCommand.WhyCommand, result.CommandResult.Command);
        Assert.AreSequenceEqual(new[] { "why", "--help" }, result.GetArguments());
    }

    [TestMethod]
    public void InvokeNuGetWhy_FallsBackToManaged()
    {
        var result = Parser.Parse(["nuget", "why", "Newtonsoft.Json"]);
        Assert.IsEmpty(result.Errors);
        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    public void InvokeTestModulesWithoutMatches_IsHandledInAot()
    {
        string rootDirectory = Path.Combine(Path.GetTempPath(), $"aot-test-modules-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDirectory);
        try
        {
            var (exitCode, stdout, _) = InvokeWithCapture(ParseAotTestCommand([
                "--test-modules", "**/*.dll",
                "--root-directory", rootDirectory,
                "--no-progress",
            ]));

            Assert.AreEqual(1, exitCode);
            stdout.Should().Contain("No test modules found");
        }
        finally
        {
            Directory.Delete(rootDirectory);
        }
    }

    [TestMethod]
    public void InvokeTestModules_AcceptsArgumentsAfterDoubleDashInAot()
    {
        string rootDirectory = Path.Combine(Path.GetTempPath(), $"aot-test-modules-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDirectory);
        try
        {
            ParseResult parseResult = ParseAotTestCommand([
                "--test-modules", "**/*.dll",
                "--root-directory", rootDirectory,
                "--",
                "--extension-option",
            ]);

            TestCommandOptions.GetBuildOptions(parseResult).TestApplicationArguments
                .Should().Contain("--extension-option");

            var (exitCode, _, _) = InvokeWithCapture(parseResult);

            Assert.AreEqual(1, exitCode);
        }
        finally
        {
            Directory.Delete(rootDirectory);
        }
    }

    [TestMethod]
    public void ParseTestModules_RejectsRootDirectoryWithoutTestModules()
    {
        ParseResult parseResult = ParseAotTestCommand([
            "--root-directory", Path.GetTempPath(),
        ]);

        Assert.HasCount(1, parseResult.Errors);
        parseResult.Errors[0].Message.Should().Contain("--test-modules");
    }

    [TestMethod]
    public void ParseTestModules_RejectsNonPositiveParallelism()
    {
        ParseResult parseResult = ParseAotTestCommand([
            "--test-modules", "**/*.dll",
            "--max-parallel-test-modules", "0",
        ]);

        Assert.HasCount(1, parseResult.Errors);
    }

    [TestMethod]
    [DataRow("test --project sample.csproj")]
    [DataRow("test --test-modules **/*.dll --framework net10.0")]
    [DataRow("test --test-modules **/*.dll --unknown-option")]
    public void InvokeUnsupportedTestShape_FallsBackToManaged(string commandLine)
    {
        var result = ParseAotTestCommand(commandLine.Split(' ')[1..]);

        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => result.Invoke(Parser.InvocationConfiguration));
    }

    [TestMethod]
    public void InvokeTestModules_WithRootDiagnostics_FallsBackToManaged()
    {
        var root = new RootCommand();
        root.Options.Add(CommonOptions.CreateDiagnosticsOption(recursive: false));
        TestCommandDefinition testCommand = TestCommandDefinition.Create(
            Environment.CurrentDirectory,
            "Microsoft.Testing.Platform");
        AotTestCommand.ConfigureCommand(testCommand);
        root.Subcommands.Add(testCommand);
        ParseResult result = root.Parse([
            "--diagnostics",
            "test",
            "--test-modules", "**/*.dll",
        ]);

        Assert.ThrowsExactly<CommandNotAvailableInAotException>(
            () => result.Invoke(Parser.InvocationConfiguration));
    }

    [TestMethod]
    public void InvokeExternalToolHelp_RendersFromAotWithoutFallback()
    {
        // Help for the external-tool commands (msbuild/nuget/vstest/format/fsi) now shells out to the
        // underlying tool from AOT instead of falling back to the managed CLI. The forwarded process
        // may fail in the test environment, but help must never request a managed fallback.
        var result = Parser.Parse(["msbuild", "--help"]);
        var exception = RecordException(() => Parser.Invoke(result));

        Assert.IsNotInstanceOfType<CommandNotAvailableInAotException>(exception);
    }

    [TestMethod]
    public void InvokeCliSchema_RendersSchemaJsonFromAot()
    {
        // --cli-schema serializes the command tree via a source-generated JsonSerializerContext,
        // so it runs entirely in AOT (no managed fallback) and emits the command surface as JSON.
        var (exitCode, stdout, _) = InvokeWithCapture(["--cli-schema"]);

        Assert.AreEqual(0, exitCode);
        // The root command name reflects the host executable, so assert on stable content instead:
        // the SDK version, the subcommands collection, and a representative built-in subcommand.
        stdout.Should().Contain($"\"version\": \"{Product.Version}\"");
        stdout.Should().Contain("\"subcommands\"");
        stdout.Should().Contain("\"build\"");
    }

    [TestMethod]
    [DataRow("dotnet bu", 9, new[] { "build", "build-server", "msbuild" })]
    [DataRow("dotnet --ver", 12, new[] { "--version" })]
    public void InvokeComplete_RendersCompletionsFromAot(string input, int position, string[] expected)
    {
        var (exitCode, stdout, stderr) = InvokeWithCapture([
            "complete",
            "--position", position.ToString(),
            input,
        ]);

        Assert.AreEqual(0, exitCode);
        Assert.IsTrue(string.IsNullOrEmpty(stderr));
        Assert.AreSequenceEqual(
            expected,
            stdout.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [TestMethod]
    [DataRow("dotnet new ")]
    [DataRow("dotnet build --framework ")]
    [DataRow("dotnet add package ")]
    [DataRow("new ")]
    [DataRow("dotnet package update ")]
    [DataRow("dotnet build --unknown-option ")]
    public void InvokeComplete_CommandSpecificCompletionsFallBackToManaged(string input)
    {
        var result = Parser.Parse(["complete", input]);

        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    public void InvokeComplete_CommandSpecificCompletionsBeyondInputFallBackToManaged()
    {
        var result = Parser.Parse(["complete", "--position", "13", "dotnet build"]);

        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    [TestMethod]
    public void ParseVersionWithExtraArgs_IsHandledGracefully()
    {
        // System.CommandLine may or may not error on extra tokens after --version.
        // The important behavior is that --version is recognized and handled.
        var result = Parser.Parse(["--version", "extra"]);

        if (result.Errors.Count == 0)
        {
            // --version is still recognized and returns 0
            Assert.AreEqual(0, Parser.Invoke(result));
        }
        else
        {
            // Extra args produce a parse error, which is also acceptable
            Assert.IsNotEmpty(result.Errors);
        }
    }

    [TestMethod]
    public void InvokeVersion_ReturnsZeroAndOutputsVersion()
    {
        var (exitCode, stdout, _) = InvokeWithCapture(["--version"]);

        Assert.AreEqual(0, exitCode);
        Assert.IsFalse(string.IsNullOrWhiteSpace(stdout), "Expected version output on stdout");
        Assert.AreEqual(Product.Version, stdout.Trim());
    }

    [TestMethod]
    public void InvokeInfo_ReturnsZeroAndContainsExpectedSections()
    {
        var (exitCode, stdout, _) = InvokeWithCapture(["--info"]);

        Assert.AreEqual(0, exitCode);
        stdout.Should().Contain(".NET SDK:");
        stdout.Should().Contain("Version:");
        stdout.Should().Contain("Commit:");
        stdout.Should().Contain("Workload version:");
        stdout.Should().Contain("MSBuild version:");
        stdout.Should().Contain("Runtime Environment:");
    }

    [TestMethod]
    public void InvokeInfo_ReportsMSBuildAndWorkloadVersions()
    {
        var (exitCode, stdout, _) = InvokeWithCapture(["--info"]);

        // Workload and MSBuild reporting used to be excluded from the AOT build; the AOT --info now
        // matches the managed CLI. Assert the MSBuild line renders a real (non-empty) version so a
        // future trim/substitution regression that blanks it out would be caught.
        Assert.AreEqual(0, exitCode);
        stdout.Should().MatchRegex(@"MSBuild version:\s+\S");
        stdout.Should().Contain("Workload version:");
    }

    [TestMethod]
    public void InvokeNoArgs_ReturnsZeroAndShowsUsage()
    {
        var (exitCode, stdout, _) = InvokeWithCapture([]);

        Assert.AreEqual(0, exitCode);
        stdout.Should().Contain("Usage:");
    }

    [TestMethod]
    [DataRow("tool list")]
    [DataRow("tool list --local")]
    [DataRow("tool run mytool")]
    [DataRow("tool uninstall mypackage")]
    [DataRow("tool search mysearchterm")]
    public void ParseAotToolCommand_HasNoErrors(string commandLine)
    {
        // The AOT-capable `tool` subcommands (local list/uninstall, run, search) parse cleanly
        // because their real implementations are linked into the AOT CLI.
        var result = Parser.Parse(commandLine.Split(' '));
        Assert.IsEmpty(result.Errors);
    }

    [TestMethod]
    [DataRow("tool list")]
    [DataRow("tool list --local")]
    public void InvokeAotToolListCommand_ExecutesWithoutManagedFallback(string commandLine)
    {
        // `tool list` is AOT-capable: the real ToolListLocalCommand is linked in. It succeeds even
        // when no manifest is present (empty output), so invoking it should return 0 rather than
        // throw CommandNotAvailableInAotException. This catches mis-wired actions that parse-only
        // tests would miss.
        var (exitCode, _, _) = InvokeWithCapture(commandLine.Split(' '));

        Assert.AreEqual(0, exitCode);
    }

    [TestMethod]
    public void InvokeAotToolSearchCommand_ExecutesWithoutManagedFallback()
    {
        string configPath = Path.Combine(Path.GetTempPath(), $"aot-tool-search-{Guid.NewGuid():N}.config");
        File.WriteAllText(
            configPath,
            """
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
              </packageSources>
            </configuration>
            """);

        try
        {
            var (exitCode, _, stderr) = InvokeWithCapture(
                ["tool", "search", "mysearchterm", "--configfile", configPath]);

            Assert.AreEqual(1, exitCode);
            stderr.Should().Contain("No NuGet package sources are configured or enabled.");
        }
        finally
        {
            File.Delete(configPath);
        }
    }

    [TestMethod]
    [DataRow("tool list --global")]                  // global list dispatches to managed CLI
    [DataRow("tool list --tool-path somepath")]      // tool-path list dispatches to managed CLI
    [DataRow("tool uninstall mypackage --global")]   // global uninstall dispatches to managed CLI
    [DataRow("tool install mypackage")]              // install is not AOT-capable
    [DataRow("tool update mypackage")]               // update is not AOT-capable
    [DataRow("tool restore")]                        // restore is not AOT-capable
    [DataRow("tool execute dotnetsay")]              // execute is not AOT-capable
    public void InvokeManagedOnlyToolCommand_FallsBackToManaged(string commandLine)
    {
        // The global/tool-path variants and install/update/restore depend on NuGet package
        // install/restore infrastructure that isn't AOT-ready, so they must signal a managed
        // fallback via CommandNotAvailableInAotException rather than execute.
        var result = Parser.Parse(commandLine.Split(' '));
        Assert.IsEmpty(result.Errors);
        Assert.ThrowsExactly<CommandNotAvailableInAotException>(() => Parser.Invoke(result));
    }

    /// <summary>
    ///  Invokes the AOT parser and captures output.
    ///  Uses BufferedReporter for Reporter.Output (used by --version, --info)
    ///  and Console.SetOut for direct Console.Out writes (used by default usage action).
    /// </summary>
    private static (int exitCode, string stdout, string stderr) InvokeWithCapture(string[] args)
        => InvokeWithCapture(Parser.Parse(args));

    private static ParseResult ParseAotTestCommand(string[] args)
    {
        var command = TestCommandDefinition.Create(
            Environment.CurrentDirectory,
            "Microsoft.Testing.Platform");
        AotTestCommand.ConfigureCommand(command);
        return command.Parse(args);
    }

    private static (int exitCode, string stdout, string stderr) InvokeWithCapture(ParseResult parseResult)
    {
        var bufferedOutput = new BufferedReporter();
        var bufferedError = new BufferedReporter();
        var originalOut = Console.Out;
        var originalErr = Console.Error;
        var stdoutWriter = new StringWriter();
        var stderrWriter = new StringWriter();

        try
        {
            Reporter.SetOutput(bufferedOutput);
            Reporter.SetError(bufferedError);
            Console.SetOut(stdoutWriter);
            Console.SetError(stderrWriter);
            InvocationConfiguration invocationConfiguration = new()
            {
                EnableDefaultExceptionHandler = false, // parity with Parser.InvocationConfiguration
                Output = stdoutWriter,
                Error = stderrWriter
            };
            int exitCode = parseResult.Invoke(invocationConfiguration);

            // Combine Reporter output and direct Console.Out output
            string reporterOut = string.Join(Environment.NewLine, bufferedOutput.Lines);
            string consoleOut = stdoutWriter.ToString();
            string stdout = string.IsNullOrEmpty(reporterOut)
                ? consoleOut
                : (string.IsNullOrEmpty(consoleOut)
                    ? reporterOut
                    : reporterOut + Environment.NewLine + consoleOut);

            string reporterErr = string.Join(Environment.NewLine, bufferedError.Lines);
            string consoleErr = stderrWriter.ToString();
            string stderr = string.IsNullOrEmpty(reporterErr)
                ? consoleErr
                : (string.IsNullOrEmpty(consoleErr)
                    ? reporterErr
                    : reporterErr + Environment.NewLine + consoleErr);

            return (exitCode, stdout, stderr);
        }
        finally
        {
            Reporter.Reset();
            Console.SetOut(originalOut);
            Console.SetError(originalErr);
        }
    }
}
