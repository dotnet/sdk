# Agent Instructions

`dotnet/sdk` builds the `dotnet` CLI and the MSBuild tasks, targets, templates, and
resolvers shared by the CLI and Visual Studio. See the [README](README.md) and the
[Developer Guide](documentation/project-docs/developer-guide.md). Rules that can be
checked are checked by code; this file holds what the checks cannot catch. Area notes
live in the nearest `AGENTS.md`; procedures live in `.agents/skills`.

## Build and test

- `build.cmd` (Windows) or `./build.sh` restores the bootstrap SDK into `.dotnet/` and
  lays down the SDK under test at `artifacts/bin/redist/<configuration>/dotnet`. Product
  tests run that layout, so make sure it contains your change before trusting them.
  Building `src/Cli/dotnet/dotnet.csproj` copies `dotnet.dll` into the layout; other
  changed assemblies need a full build.
- Build one project with `build.cmd -projects <csproj>` (do not add `-restore`/`-build`).
- Run tests with `.dotnet/dotnet scripts/RunTests.cs -- --project <test.csproj> [--filter <expr>]`
  (see `--help`). It keeps the TRX and binlog; a hand-written `dotnet test` can silently
  run nothing. Use `test/ConditionalTests.props` to find the projects for changed paths.
  Avoid `-test` and `-pack` builds in the inner loop.
- Run `node --test .github/scripts/repo-conventions.test.js` after changing workflows,
  pipelines, skills, `AGENTS.md` files, or project files; CI runs it on every PR. When you
  fix a recurring agent mistake, add a check there, a unit test, or an analyzer rather
  than more prose.

## Guardrails

- Find the component that owns a behavior before changing it. `dotnet/runtime` (host,
  BCL, NativeAOT, ILLink), `dotnet/roslyn` (compilers and their diagnostics),
  `dotnet/fsharp`, `dotnet/msbuild` (engine and core tasks), `NuGet/NuGet.Client`
  (restore), and `dotnet/project-system` own their behavior; do not work around them here,
  and do not infer ownership from a diagnostic ID.
- Study the closest existing implementation and its tests first. Mirror the change in
  sibling implementations, template variants, and shared test assets when they exist.
- CLI options and help, MSBuild properties, items, targets and task parameters, NETSDK
  diagnostics, templates, layout contents, and `PublicAPI` files are public contracts.
  Call out any intended user-visible change in your handoff.
- Edit the source, not the output: `.resx` not `.xlf` (regenerate with `/t:UpdateXlf` on
  the owning project), dotnet/docs not `documentation/manpages`, the gh-aw `.md` not the
  `.lock.yml`, Arcade not `eng/common`, Darc not `eng/Version.Details.props`.
- Prefer the BCL or an existing dependency. Restore only from `NuGet.config` feeds, and
  fix `NU19xx` audit findings instead of suppressing them.
- Keep changes focused: match the surrounding style and do not run repo-wide formatting.
  Catch only expected exceptions, never block on async code, and do not repeat expensive
  work.
- With a temporary `DOTNET_CLI_HOME`, set `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=0` before the
  first `dotnet` call, or first-run setup edits the Windows user PATH.
- Link claims about architecture, behavior, or ownership to code, an issue, or a PR, and
  say when something is inference.
- For PR validation failures, read the PR and its comments first, then use the
  `ci-analysis` skill if it is available.
