# Spec: Short vs long help (summaries and `-h` / `--help`) for the dotnet CLI

## Summary

Let commands, options, and arguments declare a one-line **summary** in addition to
their existing full `Description`. Then split help into two modes, following clap's model:

- **Short help** (`-h`, `/h`, `-?`, `/?`) uses summaries everywhere they exist,
  including the `Description:` section of the command being helped.
- **Long help** (`--help`) uses full descriptions for the command being helped and its
  options and arguments. Subcommand rows always use summaries.

If a symbol has no summary, it renders the same way in both modes as it does today.

## Motivation

- `dotnet workload search version` has a 2,843-character, 28-line `Description`
  (`PrintSetVersionsDescription` in
  `src/Cli/Microsoft.DotNet.Cli.Definitions/CommandDefinitionStrings.resx`).
  That text suits the command's own help page, but it is too long for its row in
  `dotnet workload search --help`. A one-line summary already exists:
  `ShortWorkloadSearchVersionDescription` in `src/Cli/dotnet/CliStrings.resx`.
- Today `DotnetHelpBuilder.Write` in `src/Cli/dotnet/Parser.cs` swaps in that summary
  by **mutating** `VersionCommand.Description` while help renders. The mutation
  corrupts later help output in the same process ([#52136](https://github.com/dotnet/sdk/issues/52136)). [#56974](https://github.com/dotnet/sdk/pull/56974) fixes the bug with a
  parser-wide `HelpBuilder.CustomizeSymbol` registration. That registration still keeps
  presentation data away from the symbol definition, in managed-only wiring.
- Several `dotnet test` (VSTest) option descriptions are multiple paragraphs long and
  take up most of `dotnet test --help`. Examples:
  - `CmdBlameCrashDescription`: 1,055 characters, 10 lines
  - `CmdBlameDescription`: 797 characters, 13 lines
  - `CmdTestCaseFilterDescription`: 621 characters, 6 lines
  - `CmdBlameHangTimeoutDescription`: 519 characters, 3 lines
  - `CmdLoggerDescription`: 431 characters, 4 lines
  - `CmdTestEnvironmentVariableDescription`, `CmdResultsDirectoryLayoutDescription`,
    `ConfigFileDescription`

## Prior art

| Parser | Short | Long | Where long text appears | Fallback |
|---|---|---|---|---|
| clap (Rust) | `about` / `help` | `long_about` / `long_help` | `--help` shows long text and `-h` shows short text. Subcommand listings use short text. The same split applies to args and options. | Missing long text uses short text, and missing short text uses long text. With derive, short text is the first paragraph of the doc comment. |
| cobra (Go) | `Short` | `Long` | The command's own help page shows `Long`, and the parent listing shows `Short`. Flags have only `Usage`. | Empty `Long` uses `Short`. |
| argparse (Python) | subparser `help=` | `description=` | The parent listing uses `help`, and the subcommand page uses `description`. | Each value is independent; a missing value is empty. |
| click (Python) | `short_help` | docstring / `help` | The parent listing uses `short_help`, and the command page uses the full help. | First sentence of the help text, truncated to about 45 characters |
| System.CommandLine | — | `Description` | One description is used everywhere. | n/a |

Common pattern: **listings show short text, the help subject shows long text, and each
form falls back to the other.** Of these parsers, only clap uses `-h` and `--help` as
separate modes and applies short and long text to options and arguments. This design
follows clap.

## Proposed design

### Data model: side table in Definitions (AOT-safe)

Add to `src/Cli/Microsoft.DotNet.Cli.Definitions/Help/`:

```csharp
public static class HelpMetadata
{
    // Side table keyed by symbol identity. It does not use reflection and is AOT- and trim-safe.
    private static readonly ConditionalWeakTable<Symbol, string> s_summaries = new();

    public static T WithSummary<T>(this T symbol, string summary) where T : Symbol;
    public static string? GetSummary(this Symbol symbol);
}
```

- The API works the same for `Command`, `Option<T>`, and `Argument<T>`. This includes
  symbols built by the parameterized `Create*` factories in `Definitions/Common`, which
  return plain `Option<T>` and `Argument<T>` objects rather than subclasses.
- Set summaries once when defining a symbol, in its constructor or factory. Never set
  them while help renders. Help rendering does not change symbols.
- Uses only `ConditionalWeakTable` from the base class library. No new package
  dependencies.
- Rejected alternative: an `IHasSummary` interface on definition subclasses. Most
  options and arguments do not have subclasses.
- **Factory caveat:** `CommonOptions.Create*` can return a new instance on each call.
  Factories must attach summaries to every instance they create. Summaries must not be
  added later at the call site.

### Help mode

- Add `HelpMode { Short, Long }` and expose it on `HelpContext`. `HelpContext` already
  belongs to the SDK's `HelpBuilder` fork in Definitions.
- `PrintHelpAction` and `AotPrintHelpAction` in `src/Cli/dotnet/ParserOptionActions.cs`
  and `Parser.cs` use the alias that the user typed:
  `parseResult.GetResult(helpOption)?.IdentifierToken.Value`. `--help` selects `Long`.
  `-h`, `/h`, `-?`, and `/?` select `Short`.
- The generic-help fast path in `Parser.cs` (`args is [cmd, helpArg]`) passes the mode
  through. Do not add help-alias lists. `Parser.IsHelpOption` and
  `NewCommandDefinition.IsHelpOption` already contain the same alias list.
- Help that the SDK delegates to another renderer receives the mode when that renderer
  can use it. Otherwise it ignores the mode. Delegated renderers include template engine
  help (`dotnet new`), MTP `dotnet test` help
  (`MicrosoftTestingPlatformTestCommand.Help.cs`), commands that implement `ICustomHelp`,
  and MSBuild or NuGet forwarding. These renderers are out of scope for v1; the
  [Delegated help](#delegated-help) section lists them.

### Rendering rules (`HelpBuilder`)

| Section | `-h` (Short) | `--help` (Long) |
|---|---|---|
| `Description:` (command being helped) | `summary ?? Description` | `Description` |
| `Commands:` rows | `summary ?? Description` | `summary ?? Description` |
| `Options:` rows | `summary ?? Description` | `Description` |
| `Arguments:` rows | `summary ?? Description` | `Description` |

- Decided: `-h` on a command that has a summary shows only that summary in the
  `Description:` section, as clap does. This follows from the clap-style split chosen for
  options and arguments. It is a user-visible change: `dotnet workload search version -h`
  no longer prints the full multi-line description, and users must use `--help` to see it.
- Precedence in `GetTwoColumnRow` is:
  1. An explicit `CustomizeSymbol` second-column delegate
  2. The summary, or the description, as the table specifies for the mode
  3. `Description`
- Unlike a customization, a summary does not hide the `[default: …]` suffix.
- If a mode selects `Description` and that value is empty, fall back to the summary.
- When no symbol on the page has a summary, `-h` and `--help` output is identical,
  character for character.
- Short-mode footer: when at least one summary replaced a description on the page,
  `-h` output ends with a localized line, "Use --help for more details." clap does this.
  `--help` output and `-h` output with no replaced descriptions have no footer.
- v1 does not derive summaries automatically, for example from the first sentence.
  Derivation is unreliable in localized text.

### Localization

- Store each summary as an ordinary `.resx` string beside its full description in the
  same resource file. For Definitions symbols, use `CommandDefinitionStrings.resx`.
  Name the string `<LongName>Summary`, for example `PrintSetVersionsSummary`.
- Regenerate `.xlf` files with `/t:UpdateXlf`. Never edit `.xlf` files by hand.
- Moving `ShortWorkloadSearchVersionDescription` from `CliStrings.resx` to
  `CommandDefinitionStrings.resx` (as `PrintSetVersionsSummary`) lets the Definitions
  symbol reference it. The move drops existing translations unless the localization
  team carries them over. Call out this risk in the PR.
- Add the footer string, "Use --help for more details.", to the `.resx` file that
  `HelpBuilder` uses, and regenerate the `.xlf` files.

### Parity between managed CLI and Native AOT

The managed and AOT hosts parse the same Definitions tree and render with the same
`HelpBuilder`. As a result, summaries and mode selection automatically apply to both
hosts. `AotPrintHelpAction` must pass the mode when it falls back to managed help for
`managedHelpCommands`. The workload-search-version registration from [#56974](https://github.com/dotnet/sdk/pull/56974), or the
mutation that it replaces, is no longer needed and is removed.

### Upstream System.CommandLine

Implement this feature in the SDK first. System.CommandLine 2.0 GA has one
`Description` property and no annotation bag. The SDK already owns its fork of
`HelpBuilder`. After the SDK feature ships, file a proposal for first-class
`Symbol.Summary` and short or long help mode support in dotnet/command-line-api.
Related issues are [dotnet/command-line-api#1214](https://github.com/dotnet/command-line-api/issues/1214) and [dotnet/command-line-api#1174](https://github.com/dotnet/command-line-api/issues/1174).
If upstream adds the feature, migrate the SDK side table to it.

## User-visible behavior changes

- **`-h` and `--help` produce different output for symbols that have summaries.** Today
  `-h`, `/h`, `-?`, `/?`, and `--help` all produce the same output. Documentation, the
  docs team, and scripts that parse help output may need updates.
- For commands without summaries, the output does not change.
- `dotnet workload search version -h` shows the one-line summary as its description.
  `--help` shows the full text with modes and examples.
- `-h` output that used at least one summary ends with "Use --help for more details."

## Delegated help

Decided: v1 does not pass the help mode to delegated renderers. These help paths ignore
the mode, so `-h` and `--help` stay identical for them. Forwarding can be added later
without breaking changes. Track these as follow-ups:

- Template engine help for `dotnet new <template> -h`
- MTP `dotnet test` help
- MSBuild-forwarding commands that append MSBuild help
- NuGet XPlat commands

## Rollout

1. **First PR, limited to `dotnet workload search version`:**
   - Add `HelpMetadata`, `HelpMode`, the rendering rules, and alias-to-mode mapping.
   - Add `.WithSummary(CommandDefinitionStrings.PrintSetVersionsSummary)` to
     `WorkloadSearchVersionsCommandDefinition`.
   - Remove the description mutation or the `CustomizeSymbol` registration from
     `Parser.cs`.
   - Add the short-mode footer.
   - Move the summary string, add the footer string, and regenerate the `.xlf` files.
2. **Follow-up:** add summaries to the VSTest `dotnet test` options listed in
   [Motivation](#motivation).
3. **Follow-up:** add a test that fails when a `Commands:` row has more than N rendered
   lines and the command has no summary.
4. **After the SDK feature ships:** file the upstream proposal.

## Test expectations

Add shared managed and AOT help tests. Put them in
`test/dotnet.Tests/CommandTests/Help/HelpRenderingTests.cs`, which [#56974](https://github.com/dotnet/sdk/pull/56974) adds and
links into `dotnet-aot.Tests`. If [#56974](https://github.com/dotnet/sdk/pull/56974) has not merged, add the same link. Assert
these behaviors:

- `dotnet workload search --help` and `-h` show the summary in the `version` row.
- `dotnet workload search version --help` shows the full description.
- `dotnet workload search version -h` shows the summary.
- When the same process renders parent help, then child help, the child help shows the
  full description. This is a regression test for [#52136](https://github.com/dotnet/sdk/issues/52136).
- `-h`, `/h`, `-?`, and `/?` produce the same output, and only `--help` differs.
- Help for symbols without summaries is identical in both modes and unchanged from
  today's output, character for character.
- `dotnet workload search version -h` ends with the footer. `--help`, and `-h` on a
  command where no summary replaced a description, have no footer.
- `CustomizeSymbol` second-column text overrides a summary.
- A summary attached through a `Create*` factory applies to every instance the factory
  creates.
- Affected help snapshots and baselines are updated.

## Open questions

None. All design questions are decided.
