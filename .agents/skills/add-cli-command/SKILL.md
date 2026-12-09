---
name: add-cli-command
description: >
  Add or change a dotnet CLI command, subcommand, or option across the relevant CLI projects.
  USE FOR: adding or changing a dotnet CLI command/subcommand, adding a new
  Option<T> or Argument<T>, registering a subcommand in the command tree, changing
  an option's help description or a command's runtime message, wiring a command
  parser, or updating --help output.
license: MIT
---

# Add or change a dotnet CLI command or option

See [`references/file-map.md`](references/file-map.md) for the exact file map and the
two-resx reference table. Read it before editing.

## Add an option to an existing command

1. **Declare** the option in
   `src/Cli/Microsoft.DotNet.Cli.Definitions/Commands/<Area>/<Name>CommandDefinition.cs`.
   Prefer a `CommonOptions` factory (`Common/CommonOptions.cs`) when one exists:

   ```csharp
   public readonly Option<bool> NoLogoOption = CommonOptions.CreateNoLogoOption();
   // or, declared inline:
   public readonly Option<string> OutputOption = new Option<string>("--output", "-o")
   {
       Description = CommandDefinitionStrings.BuildOutputOptionDescription
   };
   ```

   Add it to the command in the constructor: `Options.Add(OutputOption);`.
2. **Consume** it in the managed implementation under
   `src/Cli/dotnet/Commands/<Area>/...` via `definition.OutputOption`; runtime
   messages come from `CliCommandStrings.<Key>`.
3. **Strings**: add the help description to `CommandDefinitionStrings.resx` and any
   runtime message to `CliCommandStrings.resx`, then regenerate the `.xlf` siblings.
4. **Test**: add parser/validation tests under
   `test/dotnet.Tests/CommandTests/<Area>/` and update any Verify help snapshots.

## Add a new command

Everything above, plus:

1. Create `Commands/<Area>/<Name>CommandDefinition.cs` in the Definitions project.
2. Register it in the root tree
   (`Commands/DotNetCommandDefinition.cs` constructor):

   ```csharp
   Subcommands.Add(<Name>Command = new());
   ```
3. Create the managed implementation and a `<Name>CommandParser.cs` exposing
   `ConfigureCommand(...)` under `src/Cli/dotnet/Commands/<Name>/`.
4. Wire the parser in `src/Cli/dotnet/Parser.cs` `ConfigureManagedActions`:

   ```csharp
   <Name>CommandParser.ConfigureCommand(rootCommand.<Name>Command);
   ```
5. Register top-level `--help` routing in `src/Cli/dotnet/Parser.cs`:
   - Add the command name (and any top-level `Aliases`) to `CreateCommandForGenericHelp`
     unless top-level `--help` cannot use a standalone definition (such as `test`).
   - If `<Name>CommandParser.ConfigureCommand` or `ConfigureManagedActions` mutates
     help-visible structure — subcommands, options, descriptions, `ICustomHelp`, or
     completion sources on arguments/options without an explicit `HelpName` — apply that
     same setup in `TryParseGenericCommandHelp`. When Native AOT cannot produce that
     dynamic help statically, guard the `CreateCommandForGenericHelp` entry with
     `#if !CLI_AOT` and pass `rootCommand.<Name>Command` to `AotPrintHelpAction` in
     `NormalizeRootOptions` so AOT defers `--help` to the managed CLI.

> **Native AOT:** a newly registered command already *runs* under Native AOT via the
> managed fallback (the `dotnet-aot` host runs `dotnet.dll` through hostfxr), and static
> parsing and `--help` reach the AOT CLI via `Definitions` + `CreateCommandForGenericHelp`.
> Making the command execute
> **in-process** in the native binary is separate, deliberate work — follow the
> **add-dotnet-aot-command** skill when AOT support is required.

## Checklist

- [ ] Option/command declared in `Definitions`, registered in its parent's constructor.
- [ ] Managed behavior wired in `src/Cli/dotnet` and (for new/renamed top-level commands or aliases) in `Parser.cs` (`ConfigureManagedActions`, `CreateCommandForGenericHelp`, and when `--help` is dynamic, `TryParseGenericCommandHelp` / `AotPrintHelpAction`).
- [ ] Help description in `CommandDefinitionStrings.resx`; runtime message in `CliCommandStrings.resx`.
- [ ] `.xlf` files regenerated via `/t:UpdateXlf` (not hand-edited), resx + xlf committed together.
- [ ] No heavy dependency leaked into `Definitions`.
- [ ] Fixed commands report their `Name`; commands named from user or machine state set `HashTelemetryName`. Each option or argument has a reviewed `TelemetryPolicy` or remains omitted. Unannotated `bool` and enum values are collected by default. Use `AcceptOnlyFromAmongWithTracking` for fixed product-defined value sets. Follow the [`command/complete` telemetry rules](../../../documentation/project-docs/telemetry.md#commandcomplete).
- [ ] For in-process AOT execution, followed **add-dotnet-aot-command** (managed fallback applies otherwise).
- [ ] Tests added/updated; Verify `*.verified.txt` snapshots promoted if CLI output changed.
