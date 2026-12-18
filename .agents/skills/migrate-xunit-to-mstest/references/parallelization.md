# Parallelization: xUnit -> MSTest

Detailed guidance for Step 11 of the [`migrate-xunit-to-mstest`](../SKILL.md) skill.
Step numbers refer to that skill's workflow.

## How each framework parallelizes by default

| Framework | Across test classes | Within a test class | Test-class instance lifetime |
|---|---|---|---|
| **xUnit v2** | Parallel across collections (one collection per class by default) | Serial (one test method at a time) | New instance per test method |
| **xUnit v3** | Parallel across collections by default (same as v2) | Serial by default (same as v2) | New instance per test method |
| **MSTest (default)** | Serial (one class at a time) | Serial (one test method at a time) | New instance per test method |
| MSTest + `[assembly: Parallelize(Scope = ClassLevel)]` | Parallel | Serial | Same |
| MSTest + `[assembly: Parallelize(Scope = MethodLevel)]` | Parallel | **Parallel** -- more aggressive than xUnit's default | Same |

`Workers = 0` means "use all available logical cores" (MSTest's recommended default for parallel runs); any positive integer caps the worker count.

## Pick a target model -- there are three reasonable choices

**Choice A -- Match xUnit's default per-class scheduling (recommended default):**

```csharp
// Place in any .cs file at assembly scope (often AssemblyInfo.cs or GlobalUsings.cs)
[assembly: Parallelize(Workers = 0, Scope = ExecutionScope.ClassLevel)]
```

Use this when the suite was healthy on xUnit and classes used separate default collections.
It preserves parallel execution across classes and serial execution within each class, but does not by itself serialize classes in the same collection.
Translate those collections below.
Assess explicitly configured alternatives, such as xUnit v3's `ParallelMode.All`, separately.

> **REQUIRED -- explicitly tell the user why this attribute is needed.** When applying Choice A, include this sentence (verbatim or near-verbatim) in your final summary:
>
> "MSTest defaults to **serial** execution across classes (unlike xUnit, which parallelizes classes by default), so this `[assembly: Parallelize(Workers = 0, Scope = ExecutionScope.ClassLevel)]` is **required** to match the project's previous xUnit parallel-class behaviour.
> Without it, the suite would still pass but run roughly one-class-at-a-time and CI throughput would drop."
>
> The user must understand this is **opt-in** under MSTest -- a silent omission looks like a no-op but is actually a behavioural regression.

**Choice B -- Adopt MSTest's serial default:**

```csharp
// No [assembly: Parallelize] needed -- this is the default
```

Use this only when the suite has known shared-state issues (Step 1.6) that you intend to leave unfixed for now, or when wall-clock time is not a concern.
Expect significantly slower CI.

**Choice C -- Selective parallelization:**

```csharp
[assembly: Parallelize(Workers = 0, Scope = ExecutionScope.ClassLevel)]
```

Plus per-class opt-out for the classes that genuinely cannot run concurrently:

```csharp
[TestClass]
[DoNotParallelize]
public sealed class DatabaseIntegrationTests { /* ... */ }
```

Use this when most of the suite is isolated but a few classes touch shared state (one DB, fixed ports, file system locations).
`[DoNotParallelize]` prevents those classes from overlapping with any other tests in the same assembly.

> **Do not pick `ExecutionScope.MethodLevel` to match xUnit's default collection scheduling** -- it parallelizes test methods *within* a single class and can surface latent intra-class state issues.

## Translate xUnit parallelization opt-outs

| xUnit pattern | MSTest equivalent |
|---|---|
| `[assembly: CollectionBehavior(DisableTestParallelization = true)]` | Omit `[assembly: Parallelize]` (or use Choice B above) |
| `[assembly: CollectionBehavior(MaxParallelThreads = N)]` | `[assembly: Parallelize(Workers = N, Scope = ExecutionScope.ClassLevel)]` |
| `[Collection("Db")]` on multiple classes, with `DisableParallelization` omitted or `false` | When assembly parallelization is enabled, add `[DoNotParallelize]` to each member class; preserve any fixture sharing as in Step 8 |
| `[CollectionDefinition("Db", DisableParallelization = true)]` | When assembly parallelization is enabled, add `[DoNotParallelize]` to each member class to prevent overlap with other tests |

In xUnit's default collection-parallel mode, members of the same collection are always serial.
When `DisableParallelization` is omitted or `false`, other collections may still run concurrently; when it is `true`, they may not.
MSTest's `[DoNotParallelize]` is therefore more restrictive for the default case: it also prevents overlap with unrelated tests in the assembly and may reduce throughput.
It is unnecessary if assembly parallelization is disabled.
See [xUnit's scheduling](https://xunit.net/docs/running-tests-in-parallel) and [MSTest's scheduling](https://learn.microsoft.com/dotnet/core/testing/unit-testing-mstest-writing-tests-controlling-execution#donotparallelizeattribute).

## Verify after Step 13

If pass/fail counts diverge from the baseline after migration, parallelization is the first place to look:

- **More failures than baseline**: tests are now running concurrently and stomping shared state.
  Either add `[DoNotParallelize]` to the offending classes, or fix the shared state.
- **Fewer failures than baseline** (tests previously flaky now green): probably means a race condition that xUnit's scheduling exposed is now hidden by serial execution.
  Note it in a follow-up issue -- do not declare victory.
- **Same count but tests take much longer**: you forgot `[assembly: Parallelize]`.
  Add Choice A.
- **Same count but tests take much less time and occasionally fail**: you picked `MethodLevel` instead of `ClassLevel`.
  Switch to `ClassLevel`.

## Other runner config: `xunit.runner.json` migration

Delete `xunit.runner.json`.
Port relevant settings:

| `xunit.runner.json` | MSTest equivalent |
|---|---|
| `"parallelizeAssembly": false` | Default in MSTest -- no action |
| `"parallelizeTestCollections": false` | Omit `[assembly: Parallelize]` (Choice B) |
| `"maxParallelThreads": N` | `[assembly: Parallelize(Workers = N, Scope = ExecutionScope.ClassLevel)]` |
| `"methodDisplay": "method"` / `"classAndMethod"` | No equivalent (MSTest always uses class + method) |
| `"diagnosticMessages": true` | Use `--diagnostic` on the CLI, or set verbosity in `.runsettings` |
| `"preEnumerateTheories": false` | No equivalent (MSTest enumerates `[DataRow]`/`[DynamicData]` eagerly) |
| `"longRunningTestSeconds": N` | Diagnostic warning only when diagnostics are enabled. Use non-failing monitoring if needed; add `[Timeout]` only for an existing enforced timeout or an explicitly approved behavior change |
| `"appDomain": "denied"` / `"ifAvailable"` | No equivalent (MSTest uses no app domains on modern .NET) |

If the project uses xUnit traits in CI filter expressions, use `--filter "TestCategory=Unit"` for `[TestCategory("Unit")]` on both VSTest and the [MSTest MTP runner](https://learn.microsoft.com/dotnet/core/testing/unit-testing-mstest-running-tests#tests-filter).
Update CI pipelines accordingly.
