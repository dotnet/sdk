# Faster .NET builds: executive report

**Decision: keep MSBuild for compatibility, but stop running it for every
edit.** The prototype can do this today for a narrow set of C# applications.
It is not ready to replace `dotnet build`.

**Try it:** [install the local tool](README.md#try-fastbuild-on-your-app)
and run `dotnet fastbuild dev App.csproj --watch --run`. This is a real
edit, build and restart loop. No migration or patched SDK is required.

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
4. **Move boundaries only with consent.** [Copying 998 libraries into one
   group](results/README.md#source-grouping) brought first use from 77.9 s
   to **1.49 s** including migration. The same 998 calls ran. A shared edit
   reached exit in 54 ms median / 60 ms p95. This changes assembly identity;
   it is not a transparent optimization. Three of five group counts missed
   the 100 ms p95 goal.

## Where the five bets stand

| Bet | Working now | Still missing |
| --- | --- | --- |
| A. Compile the build plan | Capture SDK compiler actions, references and destinations once | Plans across restarts, arbitrary targets and Precompute integration |
| B. Persistent workspace | One resident session, indexed outputs, change journal, stdin protocol | Shared IDE/CLI service, durable snapshots and multiple writers |
| C. Different output contracts | Runnable Debug files, optional common output, watch and restart | Live deltas in the app, full build/pack/publish compatibility |
| D. Incremental Roslyn | Reference-byte pruning and shared compiler, separate delta feasibility experiment | Semantic lookup tracking and reusing binding, lowering and IL |
| E. Migration | Source grouping tool, mutation checks and SDK rebuild comparison | Automated migration of SDK tasks, packages and custom extensions |

## What's not solved

- **First use:** about 75 seconds for 1,000 projects. A short-lived CI job
  or a new agent workspace cannot count on amortizing that cost.
- **Public changes:** adding an unused public method and changing an inlined
  constant both recompile all 18 projects. Only the latter changes the
  calculation. We cannot safely skip consumers based on yesterday's calls.
- **Compatibility:** timings use controlled graphs on a two-CPU Linux host.
  An opt-in managed package path ran a template console app and library
  using a locally built NuGet package. A library edit changed the answer
  from 42 to 43 with one compilation; 14 files matched SDK Rebuild. This
  doesn't establish coverage of web apps, complex packages or large repos.

## Next decisions

| Experiment | Gate to advance | Guardrail |
| --- | --- | --- |
| Select useful assembly boundaries | Keep first run under 10 seconds and body p95 below 100 ms when editing **inside** groups too | Compare against the same app, not fewer call sites. |
| Compile independent consumers concurrently | Reduce median public-edit feedback by 20% without worsening p95 on the same machine | Same outputs, compiler count, errors and dependency order. Keep serial if it loses. |
| Try representative repositories | Publish eligible vs fallback counts, memory, first use and repeated edits | Don't generalize synthetic speedups. Require no stale successes. |

**Update rule:** after each measured iteration, update the decision, results,
misses and next gates here. Keep commands, raw observations and rejected
approaches in the [ledger](results/README.md), and rationale in the
[decision log](README.md#decision-log).
