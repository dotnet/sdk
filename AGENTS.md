# Agent Instructions

`dotnet/sdk` builds the `dotnet` CLI and the MSBuild tasks, targets, templates, and resolvers that the CLI and Visual Studio share.
See the [README](README.md) and the [Developer Guide](documentation/project-docs/developer-guide.md).

## Build and test

- `build.cmd` (Windows) or `./build.sh` restores the bootstrap SDK into `.dotnet/`.
  It also lays down the SDK under test at `artifacts/bin/redist/<configuration>/dotnet`.
  Product tests run that layout, so make sure that the layout contains your change before you trust a test result.
  Building `src/Cli/dotnet/dotnet.csproj` copies `dotnet.dll` into the layout.
  Other changed assemblies need a full build.
- To build one project, use `build.cmd -projects <csproj>`.
  Do not add `-restore` or `-build`.
- To run tests, use `.dotnet/dotnet scripts/RunTests.cs -- --project <test.csproj> [--filter <expr>]` (see `--help`).
  It keeps the TRX and the binlog.
  A hand-written `dotnet test` command can silently run no tests.
  To find the test projects for the paths that you changed, use `test/ConditionalTests.props`.
  Do not use `-test` or `-pack` builds in the inner loop.
- After you change workflows, pipelines, skills, `AGENTS.md` files, or project files, run `.dotnet/dotnet scripts/CheckRepoConventions.cs`.
  CI runs it on every pull request.

## Agent documentation

Put each type of guidance in one place:

- This file has guidance that applies to most tasks in the repository.
  Every agent session loads it, so keep it short.
- The `AGENTS.md` file nearest to the changed files has the conventions and gotchas of that area.
  Add a note there when the code does not show a rule and agents or reviewers get it wrong.
- `.agents/skills/<name>/SKILL.md` has a procedure for one type of task, for example adding a CLI command.
  Add a skill only when agents do that task better with the skill than without it.
  See [.agents/skills/AGENTS.md](.agents/skills/AGENTS.md).
- `documentation/` has explanations for people: designs, processes, and guides.
  Link to these documents from agent guidance instead of copying them.

If a check can find a broken rule, add the check instead of prose.
Use `scripts/CheckRepoConventions.cs`, a unit test, or an analyzer.
When you fix an agent mistake that recurs, add a check for it, not more prose.
In agent-facing Markdown, write one sentence per line so that each instruction is a separate line in diffs.
For ownership, review, and retirement of AI artifacts, see [AI artifacts](documentation/project-docs/ai-artifacts.md).

## Guardrails

- Find the component that owns a behavior before you change it.
  `dotnet/runtime` (host, BCL, NativeAOT, ILLink), `dotnet/roslyn` (compilers and their diagnostics), `dotnet/fsharp`, `dotnet/msbuild` (engine and core tasks), `NuGet/NuGet.Client` (restore), and `dotnet/project-system` own their behavior.
  Do not work around their behavior in this repository.
  Do not use a diagnostic ID to decide which component owns a behavior.
- Before you make a change, study the most similar existing implementation and its tests.
  Make the same change in sibling implementations, template variants, and shared test assets when they exist.
- CLI options and help, MSBuild properties, items, targets, task parameters, NETSDK diagnostics, templates, layout contents, and `PublicAPI` files are public contracts.
  In your handoff, tell the user about each user-visible change that you intended.
  Also say whether the change needs a dotnet/docs update, and route it as described in [User-facing documentation](documentation/project-docs/SDK-PR-guide.md#user-facing-documentation).
  Recommend labels and dotnet/docs issues in the handoff, but do not apply labels or file issues unless asked.
- Some files are generated from other files.
  Change the source file, not the generated file:
  - Change `.resx` files, not `.xlf` files.
    To update the `.xlf` files, build the project that owns the `.resx` file with `/t:UpdateXlf`.
  - Change the gh-aw workflow `.md` file, not its `.lock.yml` file.
  - Change the CLI documentation in the dotnet/docs repository, not `documentation/manpages`.
  - Change Arcade in the dotnet/arcade repository, not `eng/common`.
  - Use Darc to change dependency versions, not `eng/Version.Details.props`.
- Use the BCL or an existing dependency before you add a new dependency.
  Restore packages only from the feeds in `NuGet.config`.
  If NuGet reports an audit warning (`NU19xx`, for example `NU1903` for a package with a known high-severity vulnerability), update or remove the package.
  Do not suppress the warning.
- Catch only the exceptions that you expect.
  Do not block on async code, and do not repeat expensive work.
- If you set a temporary `DOTNET_CLI_HOME`, also set `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0` before the first `dotnet` command.
  Otherwise, on Windows, first-run setup adds the global tools folder to the user `PATH`.
- If PR validation fails, read the PR and its comments first.
  Then use the `ci-analysis` skill if it is available.