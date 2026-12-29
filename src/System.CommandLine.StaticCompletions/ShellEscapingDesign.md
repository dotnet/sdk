# Shell completion data escaping

## Source and SDK integration

This implementation backports [dotnet/command-line-api#2902](https://github.com/dotnet/command-line-api/pull/2902)
at commit `e679fe2d2e6a03bef1430bb87b2cd94fab361941`.
The backport includes the encoding handler, list interpolation, and allocation reductions.

The SDK owns [these providers](shells/) and [dynamic-symbol metadata](DynamicSymbolExtensions.cs).
It consumes System.CommandLine as a package, rather than building its source.
The [project file](System.CommandLine.StaticCompletions.csproj) defines this boundary.

Generated scripts call `complete --position N context`, not the upstream `[suggest:N]` directive.
The SDK-owned [CompleteCommand](../Cli/dotnet/Commands/Hidden/Complete/CompleteCommand.cs)
normalizes dynamic completion labels before writing them through `IReporter`.
This preserves the existing SDK choice of labels, rather than changing dynamic results to insertion text.

This backport does not modify packaged System.CommandLine internals.
The SDK has no matching dotnet-suggest shim sources or standalone completion benchmark project.

## Trust boundary

Completion sources can return file names, service responses, and other uncontrolled values.
Treat candidate text and descriptions as data, during generation and during shell execution.
Do not let these values become executable shell syntax.

Command-author symbol names and provider-selected syntax remain inside the trust boundary.
This implementation does not make arbitrary symbol names valid in every shell.
For example, Zsh cannot represent slash-prefixed option switches, so its provider omits those aliases.

Static candidates use `CompletionItem.InsertText` when available, otherwise `CompletionItem.Label`.
Descriptions remain separate from inserted text.

## Normalization and templates

[ShellText](ShellText.cs) normalizes each CRLF, CR, LF, and tab to one space.
It applies this rule before shell-specific encoding, so an escaper cannot omit normalization.
SDK dynamic output applies the same separator rule before writing each label as one record.

Generated scripts use LF line endings.
Providers use `StringWriter.NewLine` and `ShellText.ToScript` to remove template CRLF sequences from Windows checkouts.

Each `IShellEscaper` defines a quoting context, its delimiters, and its special characters.
`ShellText.WriteEncoded<TEscaper>` writes the delimiters, scans the input, and encodes special characters.
Unchanged spans are written directly.

[ShellTemplateHandler](ShellTemplateHandler.cs) makes encoding the default for interpolated string holes.
Literal template text is script syntax.
A string hole is data, encoded with the selected escaper.
An `IReadOnlyList<string>` hole encodes each item separately, with spaces between items.
Empty lists write no text.

The explicit wrappers are:

- `Trusted(value)` writes author-controlled syntax without encoding.
- `Encode<TOther>(value)` encodes a hole for another quoting context.
- `Separated(values, Trusted(separator))` encodes list items with a provider-selected separator.

Review each `Trusted` use against the trust boundary.
Never use a completion candidate or description as trusted text or as a separator.
Direct `TextWriter.Write` calls still require review.

## Shell contexts

### Bash

[BashShellProvider](shells/BashShellProvider.cs) encodes static word lists for two parsing stages:
the generated assignment and `compgen -W`.
`DoublySingleQuotedEscaper` preserves each candidate through both stages.
The script reads static and dynamic results line by line into `COMPREPLY`.
Quoted array insertion preserves spaces and prevents glob expansion.
Dynamic calls quote the executable, cursor position, and command text.

### Zsh

[ZshShellProvider](shells/ZshShellProvider.cs) quotes candidates for the generated script and `_arguments` evaluation.
Descriptions use separate encoders for their nested syntax.
Description backslashes are encoded before the surrounding parser can interpret them.
Dynamic results become array records and are passed to `_describe` as data.

### Fish

[FishShellProvider](shells/FishShellProvider.cs) writes candidates through `printf`.
Each candidate is a separate single-quoted argument.
Backslashes and apostrophes are escaped for Fish single quotes.
Descriptions are normalized before producing `candidate<TAB>description` records.
Dynamic results remain output records, not Fish source.

### PowerShell

[PowerShellShellProvider](shells/PowershellShellProvider.cs) constructs `CompletionResult` objects.
Single-quoted literals double ASCII apostrophes and typographic quotes U+2018, U+2019, U+201A, and U+201B.
`WildcardPattern.Escape` makes the typed completion prefix literal before `-like` matching.
Dynamic calls pass command text as an argument and wrap returned lines as completion objects.

### Nushell

[NushellShellProvider](shells/NuShellShellProvider.cs) delegates completion to the application's `complete` command.
It embeds no completion-source values.
The `lines` pipeline consumes dynamic candidates as records without evaluating them as Nushell source.

## Regression tests

[Provider tests](../../test/System.CommandLine.StaticCompletions.Tests/) cover all registered providers.
Payloads include spaces, quotes, backslashes, substitutions, shell operators, globs, record separators, and distinct insertion text.
Snapshots verify representation.
Handler tests cover lists, custom separators, empty lists, and single-item lists.

Real-shell tests generate scripts, trigger completion, compare records, and check side-effect sentinels.
Their executable fixture requires the SDK `complete --position N context` protocol.
Zsh tests use `zpty` to supply the live completion context that `_arguments` requires.
The noninteractive Fish fixture derives the cursor from its real completion buffer because `complete -C` does not supply one.
`ShellCondition` reports missing tools as skipped tests.
MSTest `OSCondition` excludes Windows because the execution fixtures require Unix tooling.
The Unix fixtures require Unix executables and do not treat an unavailable shell as a passing test.

[CompleteCommandTests](../../test/dotnet.Tests/CommandTests/Hidden/Complete/CompleteCommandTests.cs)
cover dynamic label normalization, label selection, record order, and empty output.
