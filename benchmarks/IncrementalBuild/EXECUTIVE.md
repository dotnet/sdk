# Faster .NET builds: executive report

**Decision: keep MSBuild for compatibility, but stop running it for every
edit.** The prototype can do this today for a narrow set of C# applications.
It is not ready to replace `dotnet build`.

## The goal

Make a developer's wait proportional to the change, not the size of the
repository. Count time until the application runs correctly, including the
cost of opening the workspace. A faster command that leaves stale files or
moves the wait into startup is not a win.

## Where we are

Median time in a generated 18-project application, from build request through
running and checking the result. [Twenty warm samples per case](results/README.md#first-use-and-warm-use-together).

| Developer action | Current CLI | Experimental session |
| --- | ---: | ---: |
| Open and build a fresh workspace | 1.93 s | 2.26 s |
| Run again without changes | 648 ms | 22 ms |
| Edit a shared method and run | 677 ms | **36 ms** |

The first build costs 0.33 seconds more. One ordinary edit pays that back
in this sample. The comparison is a new CLI process versus a resident
session, not a faster cold CLI. Both build real files and launch a new app.

## What we did and learned

1. **Measure the wait.** A no-change SDK build ran 1,506 tasks and no C#
   compiler. We added [separate profiles](README.md#explain-where-time-went)
   for the CLI, MSBuild engine, build session, compiler and operating system.
   We keep profiler overhead out of the latency numbers.
2. **Keep the build plan.** The first SDK build tells us exactly how to
   compile each project. After a save, the session checks what changed,
   runs only necessary compiler actions and updates the files the app needs.
   If the reference assembly is unchanged, consumers don't recompile.
3. **Stop multiplying copies.** In the 1,000-project case a single shared
   edit replaced 2,000 files. An optional shared output directory reduced
   that to two. [Build time fell from 184 to 16 ms](results/README.md#materialization-at-scale),
   but time through app exit fell only from 313 to 151 ms. Starting the app
   now accounts for most of the wait.

## What's not solved

- **First use:** about 75 seconds for 1,000 projects. A short-lived CI job
  or a new agent workspace cannot count on amortizing that cost.
- **Public changes:** adding an unused public method and changing an inlined
  constant both recompile all 18 projects. Only the latter changes the
  calculation. We cannot safely skip consumers based on yesterday's calls.
- **Compatibility:** these are controlled, package-free graphs on a two-CPU
  Linux machine. Packages, custom targets, multi-targeting, source generators
  and real repository churn are not proven. There is no production rollout.

## Next decisions

| Experiment | Gate to advance | Guardrail |
| --- | --- | --- |
| Group small libraries into fewer compilation units | Under 10 seconds to first verified run on the 1,000-project input; warm body p95 below 100 ms through exit | Explicit source migration, not a transparent build optimization. Check the original app's answer and rebuild the migrated graph with the SDK. |
| Compile independent consumers concurrently | Reduce median public-edit feedback by 20% without worsening p95 on the same machine | Same outputs, compiler count, errors and dependency order. Keep serial if it loses. |
| Try representative repositories | Publish eligible vs fallback counts, memory, first use and repeated edits | Don't generalize synthetic speedups. Require no stale successes. |

**Update rule:** after each measured iteration, update the decision, results,
misses and next gates here. Keep commands, raw observations and rejected
approaches in the [ledger](results/README.md), and rationale in the
[decision log](README.md#decision-log).
