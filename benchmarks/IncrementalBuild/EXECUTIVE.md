# Faster .NET builds: executive report

**Decision: keep MSBuild for compatibility, but stop running it for every
edit.** Preview 2 extends the fast path to ASP.NET Core, Razor, Blazor
Server, Worker services and selected NuGet graphs. It is not a replacement
for `dotnet build`.

**Try it:** [install the local tool](README.md#try-fastbuild-on-your-app)
and run `dotnet fastbuild dev App.csproj --watch --run --packages`. This is a real
edit, build and restart loop. No migration or patched SDK is required.

## The goal

Make a developer's wait proportional to the change, not the size of the
repository. Count time until the application runs correctly, including the
cost of opening the workspace. A faster command that leaves stale files or
moves the wait into startup is not a win.

## Where we are

**Web apps now work without converting projects.** On [five SDK web
templates](results/README.md#web-applications), warm builds took 47-97 ms
median instead of 345-395 ms. Through the first correct HTTP response the
improvement was smaller: 30-50%. Restarting the application now takes most
of the time. First use was slower for four templates and OpenAPI's worst
sample regressed. Next target: avoid restarting the server for eligible edits.

**Save to visible result: 52 ms median, 66 ms p95** in the installed
FastBuild tool versus 3,351 ms median, 3,962 ms p95 for `dotnet watch
--no-hot-reload`. Both restarted a short-lived console application after
each of 20 edits on Linux. The SDK watcher reevaluates after the app
exits. This is a [restart comparison](results/README.md#save-to-answer),
not a claim about Hot Reload, long-running servers or other machines.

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
   it is not a transparent optimization. Editing **inside** that one group
   cost 336 ms p95. Splitting into 32 groups kept first use below four
   seconds and both body-edit cases below 100 ms p95, but made an inlined
   constant change expensive. Pick boundaries by what changes together.
5. **Keep serial replay by default.** [Two workers](results/README.md#concurrent-replay)
   reduced unused-API median feedback from 338 to 283 ms, but p95 rose
   from 354 to 479 ms. The constant case also missed the gate. We still
   pay to recompile every consumer.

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
- **Compatibility:** the [targeted set](results/README.md#existing-applications-and-package-checks)
  went from 0/10 to 10/10 accelerated, including Contoso Crafts and a real
  console sample retargeted to .NET 11. This isn't an ecosystem coverage
  estimate. Arbitrary imports, unreviewed build extensions, multi-targeting
  and large production repos are still outside the demonstrated scope.

## Next decisions

| Experiment | Gate to advance | Guardrail |
| --- | --- | --- |
| Address first use without migration | Cut first verified run below 40 seconds on the original 1,000-project graph | Preserve all assembly identities. Compare complete output trees. |
| Prototype live updates | Under 50 ms p95 from save until a running app observes an eligible edit | Separate from durable builds; unsupported edits must restart or fail explicitly. |
| Validate Roslyn dependency predictions in shadow mode | Identify reusable work on unused additions without missing a single affected lookup | Still compile all consumers; compare diagnostics and behavior including overloads and inlined constants. |
| Try larger repositories | Measure coverage, memory and edit latency on multi-project, package-heavy services | Report the fallback reasons; don't generalize template speedups. |

**Update rule:** after each measured iteration, update the decision, results,
misses and next gates here. Keep commands, raw observations and rejected
approaches in the [ledger](results/README.md), and rationale in the
[decision log](README.md#decision-log).
