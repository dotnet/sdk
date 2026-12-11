// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.CommandLine.StaticCompletions.Shells;

namespace System.CommandLine.StaticCompletions.Tests;

[TestClass]
[OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
public class FishShellExecutionTests : ShellExecutionTestBase
{
    [TestMethod, ShellCondition("fish")]
    public async Task Preserves_static_and_dynamic_candidates_without_evaluation()
    {
        using var fixture = new CompletionExecutable();
        var generatedScript = new FishShellProvider().GenerateCompletions(CreateCommand(fixture.SideEffectPath));
        // Noninteractive complete -C supplies a buffer but no cursor. Derive the cursor from that buffer.
        var script = $$"""
            {{generatedScript}}
            function commandline
                if test "$argv[1]" = "-C"
                    string length -- (builtin commandline -cp)
                else
                    builtin commandline $argv
                end
            end
            complete -C 'completion-test-command ' |
                while read -l candidate
                    printf '%s\x1e' "$candidate"
                end
            """.ReplaceLineEndings("\n");

        var result = await RunShell(ShellTools.Resolve("fish"), ["--no-config", "-c", script], fixture.DirectoryPath);

        result.ExitCode.Should().Be(0, result.StandardError);
        var records = ParseRecords(result.StandardOutput);
        records.Should().Contain("static space\tdescription ' \" $ ` \\   second line");
        records.Select(record => record.Split('\t')[0]).Should().BeEquivalentTo(
            ExpectedStaticCandidates(fixture.SideEffectPath)
                .Concat(ExpectedDynamicCandidates(fixture.SideEffectPath))
                .Distinct());
        File.Exists(fixture.SideEffectPath).Should().BeFalse();
    }
}
