# Faster .NET builds: executive report

See it on a small solution: [worked examples](EXAMPLES.md). How it all fits
together: [architecture](ARCHITECTURE.md). What's needed to make it real, and
the shortcuts so far: [roadmap](ROADMAP.md). **Build shapes accepts only 1 of
222 projects in ten real repositories today.**

## Stop asking the SDK the same question

**A fresh 100-project build took 2.5 seconds instead of 24.3.** The SDK's
decisions rarely change between builds, so the prototype now saves them
and reuses them when every tracked input is the same. **All the code is
still compiled**, and the output still matches byte for byte.

![At 100 projects dotnet build takes 24.3 seconds, build shapes 6.4 and saved shapes 2.5.](illustrations/saved-shapes.svg)

| Fresh build, median | `dotnet build` | Tiered PGO off | Saved shapes |
| --- | ---: | ---: | ---: |
| 20 projects, flat | 8.0 s | 6.0 s | **1.5 s** |
| 59 projects, layered | 20.6 s | 13.5 s | **2.2 s** |
| 100 projects, flat | 24.3 s | 14.6 s | **2.5 s** |

Saved shapes also runs with tiered PGO off, so the fairer gain at 100
projects is 5.9 times. New commits, code edits and new files or projects of
a known kind keep the saved answers.

**It now survives what CI changes.** With a new folder, commit and run ID
before every build, 100 projects took a median **2.3 seconds, against 24.6**.
This was simulated on one machine. A real CI machine also has to download the
SDK, packages and saved answers, which we haven't measured.

These are small generated projects on one 2-CPU Linux machine, and irregular
projects still use `dotnet build`. [Results](results/README.md#saved-shapes-in-ci) ·
[Decision 021](decisions/021-saved-shapes.md) · [Decision 022](decisions/022-portable-shapes.md)

## Most projects don't need their own SDK run

**A fresh 100-project build took 7.0 seconds instead of 25.2.** The
build shapes prototype runs the real SDK once per *kind* of project, derives
every other project's files, and compiles everything in one process.

![Three stand-ins go through the SDK, then 100 projects compile in one process. Fresh builds at 50 and 100 projects take less than half as long.](illustrations/shapes.svg)

| Fresh build, median | `dotnet build` | Tiered PGO off | Shapes |
| --- | ---: | ---: | ---: |
| 50 projects, flat | 15.1 s | 10.4 s | **6.0 s** |
| 59 projects, layered | 21.5 s | 13.5 s | **7.5 s** |
| 100 projects, flat | 25.2 s | 15.6 s | **7.0 s** |

Shapes also runs with tiered PGO off, so the last two columns are the
fairer comparison: 2.2 times faster at 100 projects.

**The files match.** Every compared output was byte-identical, and the
next `dotnet build` recompiled nothing.

**It isn't ready for real repositories.** Custom targets, conditions and
other irregular projects use ordinary `dotnet build` instead. It was no
faster than turning PGO off at 19 layered projects, and mixed package
versions lose most of the sharing. We haven't run 1,000 projects.
[Results](results/README.md#build-shapes) · [Decision 020](decisions/020-build-shapes.md)

## A fresh build can be a third faster today

**Set `DOTNET_TieredPGO=0` in CI.** Ordinary `dotnet build` with the stock
SDK fell from a median **25.4 to 16.6 seconds** at 102 projects, and from
15.1 to 9.4 at 50. No patched tools and no project changes. Small builds
gain less: 13% at 3 projects.

![Fresh builds at 50 and 102 projects are more than a third shorter with tiered PGO off.](illustrations/tiering.svg)

The runtime spends effort profiling code for a long-running process, but a
fresh build may end before that pays off. When build processes were
reused, PGO off still led in total time after 19 builds in all four
passes. **This is one 2-CPU Linux machine.** Try it on larger machines and
real repositories before changing a default.
[Results](results/README.md#tiered-pgo) · [Decision 019](decisions/019-tiered-pgo.md)

## One compiler that sees every project

Compiling 1,000 separate assemblies in one warm process took a median
**4.8 seconds instead of 8.6**, with identical output files. This is
compiler time only. It shows we can keep every assembly without repeating
the setup for each one.
[Results](results/README.md#workspace-compilation) · [Decision 018](decisions/018-workspace-compilation.md)

These are targets, not results:

| Scenario | Stretch target |
| --- | ---: |
| 1,000 projects, fresh build, separate assemblies | under 10 s |
| Fresh checkout with a shared build cache | under 2 s |
| Nothing changed, new CLI process | under 50 ms |
| Method body edit | under 50 ms |
| Unused public API added | under 100 ms |

## Can we finish just one project?

**Yes.** MSBuild can discover all 18 projects, then register tasks and
targets for just the entry project without repeating its property, import
or item work. That saved a median **43 ms (13% paired)** versus evaluating
every project fully, with **9% less allocation**. It won 11 of 16 pairs.
The clock stops before target execution. This is not a `dotnet build` gain.

![All projects reach items. One registers tasks and targets; the other 17 stop.](illustrations/resume.svg)

When we finished all 18 projects, **one run got slower and the other
got faster** by elapsed-time medians. Keep this optional. The real
opportunity is deciding which projects need execution, not pausing
everything by default. The [evaluator experiment](results/README.md#resumable-evaluation)
matched 108 SDK query results in a separate check. It did not rebuild
the full engine. [Decision 017](decisions/017-resumable-evaluation.md).

## Where graph setup time goes

**Focus on evaluating projects, not sorting the graph.** In 80 full
graph measurements, at least one project was being evaluated for a
median **99.6%** of elapsed time. Only 1.4 ms typically fell outside
those intervals. Parallel graph work can overlap evaluation, so this is
not a breakdown of CPU time.

![Unchanged discovery reused all 18 projects, local changes reused 17, and shared property changes required 18 fresh evaluations.](illustrations/graph.svg)

**Without a previous plan**, stopping after items cut median paired
discovery time by 16% and 24% in two runs. Those partial projects
cannot execute targets. **With previous evaluations**, an unchanged
graph took 2.5-3.1 ms to rediscover. Changing one dependency took
66-89 ms. These are [graph-only results](results/README.md#graph-setup),
not build times. [Decision 016](decisions/016-graph-setup.md).

## Do we need to ask each project again?

**Keep the SDK's rules, but let a parent read answers its dependencies
have already produced.** In an 18-project metadata experiment, 69 nested
MSBuild calls became 35 local reads. The other 34 calls had nothing to
return. When hooks supplied content and manifests, we still needed all
68 reads on that graph. Both paths returned the same items and metadata.

![Median request time fell on both graphs in two runs, even when all 68 queries had to be answered.](illustrations/queries.svg)

The [request phase](results/README.md#project-queries) improved even when
the number of calls didn't. But graph setup still took **68-74%** of
candidate time across the four sets of medians. This is **not** a full
build: no restore, compilation or deployment. [Decision 015](decisions/015-project-queries.md)
explains the result-sharing design.

## Recompile only the consumers whose code changes

**The biggest new result is inside Roslyn's compilation workload, not
MSBuild scheduling.** Adding an unused public method changed every
consumer DLL and PDB but **none of their method bodies**. The debugger
records which reference assemblies were used. We can update those
records and the resulting file identities without compiling the code again.

![With sixteen consumers, an unused method needed zero recompiles, a local constant or implicit Add needed one, and a shared constant needed all sixteen.](illustrations/fanout.svg)

The [shadow experiment](results/README.md#compiler-fanout) reproduced
**460 consumer DLL/PDB pairs byte for byte without recompiling them on
the selective path**. We still compiled everything independently to check.
Median time for the 16 consumers fell from **275.8 to 1.4 ms** for the
unused method. The shared constant changed 800 methods and the selective
median was slower. These are **in-memory consumer times**, not SDK builds.

**Don't ship this predictor.** A real source generator changed a method
that the lookup index predicted was unaffected. The next investment is
compiler-owned dependency tracking, including implicit calls and generator
inputs. [Decision 014](decisions/014-compiler-fanout.md) explains why.

## First run still misses the goal

**Ordinary builds now have a separate [MSBuild scheduler experiment](https://github.com/dotnet/msbuild/commit/366acf9f2d8894aff047f24c09efcf8018de06f9).**
On a fresh 1,000-project build with no running build or compiler server,
time through verified exit fell from **116.30 to 100.75 seconds** in one
pair. All 7,997 checked files matched. That is a promising observation,
not a repeatable speedup yet, and still far above the 40-second goal.
At 18 projects, four cold pairs were effectively tied. See the
[paired results](results/README.md#ordinary-build-scheduler) before
comparing this with the much larger development-loop gains.

![A single 1,000-project cold pair took 116.30 seconds with the control and 100.75 with the scheduler. The goal is below 40 seconds.](illustrations/cold-start.svg)

## Can we keep every assembly without repeating setup?

Two experiments now change **ordinary SDK builds**, independently of the
scheduler and FastBuild. Both keep project boundaries. Neither has a
measured end-to-end speedup yet.

![The SDK rechecks paths before skipping conflict work. MSBuild rechecks target order but still expands each project's hooks. A new generated target forces a new plan.](illustrations/shared-work.svg)

**SDK:** All 18 projects passed the same 176 references to conflict
resolution. Instead of building another table of possible conflicts, the
task can verify that the last collision-free list still applies. It
allocated **8.7-8.9% fewer bytes inside that task** in four replay pairs.
The output and diagnostic hashes matched. This isn't 9% off a build.

**MSBuild:** A probe evaluated 18 projects with restore and build settings.
After the first evaluation, **36 of 36** could reuse the same decisions
about which target declarations win. Adding a generated target forced
a new plan. We still evaluated every project. This tested the ordering
algorithm, not a rebuilt engine or an actual NuGet restore.

**Next gate:** compare each change and both together on fresh builds,
including projects with different imports and packages. Keep only changes
that reduce the wait through a correct application run. [Evidence and
reproduction](results/README.md#sharing-project-setup) · [Decision 013](decisions/013-shared-work.md)

## What you can run today

**FastBuild is an opt-in development loop, not a new MSBuild or a new
compiler.** It runs the real SDK once, then replaces repeated project builds
with a small scheduler for supported C# and Razor edits. Installing it
doesn't change `dotnet build`, IDE builds, CI or publishing.

**Try it:** [install the local tool](README.md#try-fastbuild-on-your-app)
and run `dotnet fastbuild dev App.csproj --watch --run --packages`. This is a real
edit, build and restart loop. No migration or patched SDK is required.

## What gets cached?

The [session](BuildPlan.cs) keeps a recipe, not a library of previously
built binaries. MSBuild resolves the graph, references and generated files.
We [capture](Capture.targets) each compiler invocation and index where
its outputs belong. A brand-new edit benefits even on its first occurrence.

| Request | What runs |
| --- | --- |
| Open a session | SDK restore and Rebuild, then capture and validate the plan |
| Nothing changed | Check the filesystem journal or scan contents. No evaluation, targets or compilation |
| Edit a method body | Invoke the SDK's Csc task and Roslyn server for that project. Copy DLL/PDB to consumers. Skip recompiling them if the reference assembly is unchanged |
| Change a public constant | Recompile consumers too. Roslyn still compiles entire affected projects |
| Change the project, settings or static assets | Replan through the SDK. Unsupported graphs get no fast path |

Quitting drops the plan. There's no shared cache across machines or sessions.
`--run` starts a **new process** after a successful edit, not Hot Reload.

## The goal

Make a developer's wait proportional to the change, not the size of the
repository. Count time until the application runs correctly, including the
cost of opening the workspace. A faster command that leaves stale files or
moves the wait into startup is not a win.

## Where we are

**Ordinary builds, separate from FastBuild.** We dropped the hand-written
compiler frontend. The [SDK and MSBuild experiments](results/README.md#ordinary-sdk-and-msbuild)
fixed a stale build under a custom SDK root. Skipping empty package
lookups and unnecessary batching analysis did **not** produce a clear
end-to-end win. Both performance experiments stay on separate branches.
None of these changes explains the much larger preview
numbers below. [Decision 010](decisions/010-engine.md) explains the boundary.

**How we compare the next changes.** Investigate engine scheduling and
SDK target work in parallel. [Profile them separately](decisions/012-paired-profiles.md)
against the same control, then together. The runner now separates build
latency, child CPU and application startup through verified exit. Only
uninstrumented runs count toward the latency goals.

**Preview 3: a 20-project Blazor app.** A package-backed Razor library
renders a result from 18 generated C# projects. Median milliseconds across
[ten edits per case](results/README.md#multi-project-blazor). Both sides
start a fresh server; the HTTP columns include the build.

| Edit | SDK build | FastBuild | SDK through HTTP | FastBuild through HTTP |
| --- | ---: | ---: | ---: | ---: |
| Shared method | 1,244 | 25 | 1,709 | 705 |
| Razor library component | 1,909 | 40 | 2,543 | 549 |
| Inlined constant | 1,787 | 571 | 2,258 | 1,028 |

The shared edit compiled one project, the constant all 20. For a shared
edit, even a zero-cost build would still leave **674 ms median** in server
startup and the request. This is the case for measuring live updates
separately from optimizations to ordinary builds.

**Web apps now work without converting projects.** On [five SDK web
templates](results/README.md#web-applications), warm builds took 47-97 ms
median instead of 345-395 ms. Through the first correct HTTP response the
improvement was smaller: 30-50%. Restarting the application now takes most
of the time. First use was slower for four templates and OpenAPI's worst
sample regressed.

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
| D. Incremental Roslyn | Byte-exact relinking in a shadow experiment, plus reference-byte pruning in FastBuild | Complete compiler lookup and generator dependencies, reusing binding and lowering |
| E. Migration | Source grouping tool, mutation checks and SDK rebuild comparison | Automated migration of SDK tasks, packages and custom extensions |

## What's not solved

- **First use:** the earlier 75-second session startup and the new
  process-cold CLI comparison use different engines and server lifetimes.
  The scheduler avoids repeated searches, not the underlying evaluations,
  target executions or compilations. No general cold-build win yet.
- **Public changes:** the existing SDK and FastBuild still recompile all
  18 projects for both edits. The compiler experiment above has a different
  workload and is not enabled in either path.
- **Compatibility:** the [targeted set](results/README.md#existing-applications-and-package-checks)
  went from 0/10 to 10/10 accelerated, including Contoso Crafts and a real
  console sample retargeted to .NET 11. This isn't an ecosystem coverage
  estimate. Arbitrary imports, unreviewed build extensions, multi-targeting
  and large production repos are still outside the demonstrated scope.

## Next decisions

| Experiment | Gate to advance | Guardrail |
| --- | --- | --- |
| Address first use without migration | Repeat cold measurements in reverse order, then cut first verified run below 40 seconds on the original 1,000-project graph | Preserve all assembly identities. Compare complete output trees and measure scheduler CPU separately. |
| Prototype live updates | Under 50 ms p95 from save until a running app observes an eligible edit | Separate from durable builds; unsupported edits must restart or fail explicitly. |
| Move dependency recording into Roslyn | Predict changed outputs and diagnostics on real package and generator graphs; account for initial indexing | Keep the full compiler oracle. Any unknown generator input forces rerun. |
| Try larger repositories | Measure coverage, memory and edit latency on multi-project, package-heavy services | Report the fallback reasons; don't generalize template speedups. |

**Update rule:** after each measured iteration, update the decision, results,
misses and next gates here. Update the illustrations when their evidence
changes; keep a readable still frame and label simulations separately from
timings. Keep commands, raw observations and rejected
approaches in the [ledger](results/README.md), and rationale in the
[decision log](README.md#decision-log).
