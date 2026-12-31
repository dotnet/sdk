# Test Agent Instructions

Guidance for changes under `test/`.

## Where things live

- **`Microsoft.NET.TestFramework.MSTest`** is the shared MSTest harness — test base
  classes, conditional-test attributes, and assertion helpers that test projects build on.
- Test projects are grouped by area.
- **`test/TestAssets/`** holds inputs, not tests.

## Conventions & gotchas

- **Derive from `SdkTest`** (in `Microsoft.NET.TestFramework.MSTest`). This gives you
  `TestAssetsManager`, `Log` (wired to MSTest's `TestContext`), and
  `BinLogArgument(...)` for binlog paths collected by Helix. It also initializes the
  SDK/MSBuild environment before in-process MSBuild APIs such as `ProjectCollection`
  cache toolset paths.
- **Use `SdkTestContext.Current` for paths** — never hardcode paths or manually discover
  locations at runtime (e.g. walking up directories):

  | Need | API |
  | --- | --- |
  | `dotnet` executable (the built SDK) | `SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath` |
  | Repo root (nullable in Helix) | `SdkTestContext.Current.ToolsetUnderTest.RepoRoot` or `SdkTestContext.GetRepoRoot()` |
  | Test execution directory | `SdkTestContext.Current.TestExecutionDirectory` |
  | Test assets root | `SdkTestContext.Current.TestAssetsDirectory` (or `TestAssetsManager` from base class) |

  **Never** use `.dotnet/dotnet` or `Process.Start("dotnet", ...)` without going through
  `DotNetHostPath` — this ensures the test exercises the built SDK, not a globally
  installed one.
- **Test build binlogs.** `MSBuildCommand` and `DotnetBuildCommand` can capture
  binlogs when `DOTNET_SDK_TEST_BINLOG_DIRECTORY` is set to an absolute path.
  The `run-tests` skill's `--test-binlogs` option creates a separate directory per
  test-run iteration. Keep capture opt-in; a command that must not participate can set
  `DisableTestBinlogCapture = true`. Explicit logger destinations remain in place,
  with changed logs archived for retention. See the [run-tests skill](../.agents/skills/run-tests/SKILL.md)
  for local retention and response-file behavior.
- **Test asset placement.** Put test inputs (projects, packages, workloads, etc.) in
  `test/TestAssets/`. They are automatically deployed to Helix via `test/UnitTests.proj`.
- **Prefer `TestProject` and the existing helpers and assets.** Change project XML
  (for example with `TestProject.ProjectChanges`) or add a new asset only when the
  helpers cannot express the scenario
  ([#3275](https://github.com/dotnet/sdk/pull/3275), [#18459](https://github.com/dotnet/sdk/pull/18459)).
- **Make each test prove the behavior.**
  - The test must go through the code path that it claims to test
    ([#2196](https://github.com/dotnet/sdk/pull/2196)).
  - Hard-code expected values. Do not calculate them with the code under test
    ([#16530](https://github.com/dotnet/sdk/pull/16530)).
  - Use an exception assertion (`Assert.ThrowsExactly` or `.Should().Throw<T>()`), not
    try/catch with a forced failure.
  - Do not use arbitrary short timeouts, and do not make an assertion weaker so that it
    accepts nondeterministic results
    ([#55618](https://github.com/dotnet/sdk/pull/55618), [#54801](https://github.com/dotnet/sdk/pull/54801)).
    To test timeout behavior, inject a `TimeProvider` and advance a manual clock while
    the operation waits on a gate, instead of racing real delays against a real timeout
    ([#57654](https://github.com/dotnet/sdk/issues/57654)).
  - Give each theory case its own test directory, so that a second local run still
    passes ([#11317](https://github.com/dotnet/sdk/pull/11317), [#16521](https://github.com/dotnet/sdk/pull/16521)).
  - When a test changes an input and expects MSBuild `Inputs`/`Outputs` to rebuild,
    first wait until a newly written file is timestamped later than the existing
    outputs, then write the input normally. File timestamps advance in coarse ticks and
    lag `DateTime.UtcNow`: an immediate write can tie with an output and look up to
    date, while stamping an input with `DateTime.UtcNow` can leave regenerated outputs
    older than it ([#57354](https://github.com/dotnet/sdk/issues/57354)).
- **Audit before raising parallelism.** New MSTest projects are repo-defaulted to `None`
  in `test/Directory.Build.props` until their shared resources have been audited.
  Runnable test projects override that default with `ClassLevel` or `MethodLevel` when
  safe; keep `None` only when the whole assembly depends on one inherently serial
  resource. Raising the scope without an audit causes Helix over-subscription/timeouts
  and test interference.
- **In parallelized projects, prefer `[ResourceLock]` over `[DoNotParallelize]`.** In the
  projects that opt in, MSTest's parallel-safety analyzers
  (MSTEST0073–MSTEST0077) are active, and `MSTestAnalysisMode=Recommended` plus
  `TreatWarningsAsErrors` makes them build errors.
  Fix them in this order:
  1. **Eliminate the shared state** — pass an environment variable to the child process
     via `TestCommand.WithEnvironmentVariable(...)` instead of
     `Environment.SetEnvironmentVariable`, and give each test its own scratch directory
     with a distinct `identifier:` on `TestAssetsManager`.
  2. **Declare `[ResourceLock(...)]`** on the specific tests that must serialize, and
     restore the previous value in a `finally`. A lock serializes only against tests
     declaring the same key. `WellKnownResources` exposes `EnvironmentVariables`,
     `CurrentDirectory` and `Console` as `const string`s (not `[Flags]`), and the
     attribute takes a single resource, so stack it when a test needs several:
     ```csharp
     [ResourceLock(WellKnownResources.EnvironmentVariables)]
     [ResourceLock(WellKnownResources.CurrentDirectory)]
     ```
  3. **`[DoNotParallelize]`** only when the code under test also shares state a lock cannot
     cover (a process-wide static cache, for example) — it defers the whole class to a
     serial tail. Say in a comment why a lock is insufficient.
- **MSTest output is live.** `test/testconfig.json` is copied beside each MSTest
  test executable as `<AssemblyName>.testconfig.json`, so console, trace, and
  `TestContext` output is both captured in the result and shown while the test runs.
- **Use MSTest's built-in combinatorial data support.** Import
  `Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial` for
  `[CombinatorialData]`, `[CombinatorialValues]`, and `[CombinatorialRange]`; do not add
  the third-party `Combinatorial.MSTest` package.
- **Run all local tests through `run-tests`.** It selects and executes the appropriate
  test platform while preserving actionable output and diagnostics.
- **Map new substantive test areas for targeted testing.** Prefer adding a
  `ConditionalTestScope` when reliable trigger paths can be defined. When the area is too
  broad for practical conditional filtering, add its primary project to the fallback
  table in the `run-tests` skill.
- **Skips must point to a tracking issue URL** — `[Ignore("https://github.com/dotnet/sdk/issues/N")]`.
- **Verify (approval) snapshots**: `*.verified.*` is checked in; the runner writes a
  `*.received.*` on mismatch — promote received → verified when you change output
  intentionally, and never commit `*.received.*` (only some snapshot dirs git-ignore
  them). (See `src/Cli/AGENTS.md` for the CLI-specific detail.)
- Helix work-item partitioning is driven by `test/UnitTests.proj` (per-project method
  limits/multipliers) — relevant if a project's tests are unusually slow or numerous.

## Helix deployment

CI runs SDK tests on Helix machines where the repo layout differs from a local dev box.
The conventions above (SdkTest, SdkTestContext, test asset placement) handle most cases.
This section covers the additional Helix-specific concerns.

### Deploying extra files to the test execution directory

If a test needs files at runtime beyond the test assembly and test assets (scripts,
`.props`/`.targets` files, etc.), add them to `TestExecutionDirectoryFiles` in
`test/UnitTests.proj`:

```xml
<TestExecutionDirectoryFiles Include="$(RepoRoot)path\to\file.targets">
  <DestinationFolder>relative/subfolder/</DestinationFolder>
</TestExecutionDirectoryFiles>
```

Files listed here are copied to `TestExecutionDirectoryFiles\` inside the Helix payload
and become available under `SdkTestContext.Current.TestExecutionDirectory`.

### Validate locally in a simulated Helix layout

Consider validating in a simulated Helix layout when your tests reference paths, use
test assets, or add new Helix payload (`TestExecutionDirectoryFiles`). See
[Repro Helix Failure](../documentation/project-docs/repro-helix-failure.md) for the
steps to create a local Helix test layout and run tests against it.
