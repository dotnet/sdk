// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine.Completions;
using System.CommandLine.StaticCompletions.Shells;

namespace System.CommandLine.StaticCompletions.Tests;

[TestClass]
[OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
public class ZshShellExecutionTests : ShellExecutionTestBase
{
    [TestMethod, ShellCondition("zsh")]
    public async Task Preserves_dynamic_candidates_without_evaluation()
    {
        using var fixture = new CompletionExecutable();
        var command = new Command("completion-test-command")
        {
            new Argument<string>("dynamic") { IsDynamic = true }
        };
        var capturedCompletionsPath = Path.Combine(fixture.DirectoryPath, "zsh-completions");
        var capture = $$"""
            _describe() {
                printf '%s\x1e' "${(@)argv[2,-1]}" > {{capturedCompletionsPath}}
            }
            """;

        var records = await CompleteInInteractiveShell(fixture, command, capture, capturedCompletionsPath);

        records.Should().BeEquivalentTo(
            ExpectedDynamicCandidates(fixture.SideEffectPath),
            options => options.WithStrictOrdering());
        File.Exists(fixture.SideEffectPath).Should().BeFalse();
    }

    [TestMethod, ShellCondition("zsh")]
    public async Task Preserves_static_candidates_without_evaluation()
    {
        using var fixture = new CompletionExecutable();
        var argument = new Argument<string>("static");
        argument.CompletionSources.Add(_ =>
        [
            new CompletionItem(
                label: $"$(touch {fixture.SideEffectPath})",
                documentation: "description ' \" $ ` \\ \n second line")
        ]);
        var command = new Command("completion-test-command") { argument };
        var capturedCompletionsPath = Path.Combine(fixture.DirectoryPath, "zsh-completions");
        var capture = $$"""
            compadd() {
                for candidate in "$@"; do
                    case "$candidate" in
                        *'$('*)
                            printf '%s\x1e' "$candidate" >> {{capturedCompletionsPath}}
                            ;;
                    esac
                done
                builtin compadd "$@"
            }
            """;

        var records = await CompleteInInteractiveShell(fixture, command, capture, capturedCompletionsPath);

        records.Should().Contain($"$(touch {fixture.SideEffectPath})");
        File.Exists(fixture.SideEffectPath).Should().BeFalse();
    }

    private static async Task<string[]> CompleteInInteractiveShell(
        CompletionExecutable fixture,
        Command command,
        string capture,
        string capturedCompletionsPath)
    {
        var generatedScriptPath = fixture.WriteFile(
            "completion.zsh",
            new ZshShellProvider().GenerateCompletions(command));
        var readyPath = Path.Combine(fixture.DirectoryPath, "ready");
        var initializePath = fixture.WriteFile("initialize.zsh", $$"""
            autoload -Uz compinit
            compinit -D
            source {{generatedScriptPath}}
            {{capture}}
            : > {{readyPath}}
            """.ReplaceLineEndings("\n"));
        // _arguments requires a live completion context. zpty drives Tab in a real interactive shell.
        var script = $$"""
            zmodload zsh/zpty || exit 1
            zpty -b completion {{ShellTools.Resolve("zsh")}} -f
            zpty -w completion 'source {{initializePath}}'
            for attempt in {1..200}; do
                [[ -f {{readyPath}} ]] && break
                sleep 0.05
            done
            if [[ ! -f {{readyPath}} ]]; then
                zpty -d completion
                print -u2 'The completion shell did not initialize.'
                exit 1
            fi
            zpty -w -n completion $'completion-test-command \t'
            for attempt in {1..200}; do
                [[ -s {{capturedCompletionsPath}} ]] && break
                sleep 0.05
            done
            zpty -d completion
            """.ReplaceLineEndings("\n");

        var result = await RunShell(
            ShellTools.Resolve("zsh"),
            ["-f", "-c", script],
            fixture.DirectoryPath);

        result.ExitCode.Should().Be(0, result.StandardError);
        File.Exists(capturedCompletionsPath).Should().BeTrue(result.StandardOutput + result.StandardError);
        return ParseRecords(File.ReadAllText(capturedCompletionsPath));
    }
}
