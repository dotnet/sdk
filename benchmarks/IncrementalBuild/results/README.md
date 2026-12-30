# Benchmark ledger

Start with the [executive report](../EXECUTIVE.md) for the decision and
[installation instructions](../README.md#try-fastbuild-on-your-app) to try it.
These experiments measure different waits. Compare **within a row or paired
series**, not across sections.

| Question | What the clock includes |
| --- | --- |
| [Can CI reuse the SDK's answers?](#saved-shapes-in-ci) | Fresh builds in a new folder with a new commit and run ID. One machine, no downloads. |
| [Can the SDK's answers be reused?](#saved-shapes) | The same fresh builds, after an earlier build saved what the SDK decided. |
| [Can similar projects share one SDK run?](#build-shapes) | Fresh builds from the command line, including restore, for the prototype and ordinary `dotnet build`. |
| [Does a runtime setting slow builds down?](#tiered-pgo) | Ordinary stock `dotnet build`, fresh and with reused processes. |
| [Can one compiler see every project?](#workspace-compilation) | In-process compiler work for 1,000 assemblies. No SDK or MSBuild time. |
| [Can evaluation resume without starting over?](#resumable-evaluation) | Discover 18 projects, then finish zero, one or all. SDK queries checked separately. |
| [What makes graph setup expensive?](#graph-setup) | Evaluation and topology, with and without prior evaluated state. No targets run. |
| [Can projects share completed answers?](#project-queries) | Fresh static graph and real metadata targets. No restore, compilation or deployment. |
| [Can we skip recompiling consumers?](#compiler-fanout) | In-memory Roslyn consumer work, including relinking. Not SDK wall time. |
| [What work repeats across projects?](#sharing-project-setup) | Offline task allocations and evaluation structure, not timings. |
| [Does scheduling help first use?](#ordinary-build-scheduler) | Alternating ordinary CLI builds with empty output trees; a separate cohort starts fresh build and compiler processes. |
| [Can ordinary builds skip work?](#ordinary-sdk-and-msbuild) | Real SDK targets and matched MSBuild engines, without FastBuild. |
| [Does it work across project boundaries?](#multi-project-blazor) | Shared library, Razor component and constant edits through a verified response in a 20-project app. |
| [What does a web developer wait for?](#web-applications) | Build request to files, then through a verified response from a new server. No watcher. |
| [How fast is an actual save?](#save-to-answer) | File replacement, watcher, build and first console answer. Both watchers restart. |
| [Does it pay back startup cost?](#first-use-and-warm-use-together) | Initial plan vs first CLI build, then repeated builds through verified process exit. |
| [What happens at 1,000 projects?](#materialization-at-scale) | Build and exit with normal vs shared outputs. [Grouping](#source-grouping) changes assembly identities. |
| [Where did the time go?](#attribution-not-latency) | Traces and counters from separate instrumented runs, not timing samples. |

In the raw web and build CSVs, `-1` is first use, `0` is warmup and positive
rounds make up the warm results. **Through** times already include build
time. Don't add the columns. To isolate startup, subtract the two times
*in each row* before computing a percentile.

## Saved shapes in CI

A simulated CI run: before every timed build, the tree moves to a new folder,
gets a new commit and a new `GITHUB_RUN_ID`. One earlier run saved the SDK's
answers. Fresh builds including restore, new processes, SDK 11.0.101, order
rotated each round. Medians in seconds, with the range for CI.
[Data](shapes-ci.csv).

| Graph | Projects | Runs | `dotnet build` | PGO off | Shapes | Shapes in CI |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Flat | 20 | 5 | 8.64 | 6.79 | 4.44 | **1.50** (1.28-1.63) |
| Layered | 59 | 5 | 21.74 | 14.24 | 9.79 | **2.54** (2.00-2.68) |
| Flat | 100 | 4 | 24.63 | 16.18 | 6.82 | **2.28** (2.01-2.60) |

At 100 projects that's **7.1 times faster than PGO off**, the fairer
comparison, or 10.8 times against the default. The session was interrupted
before a fifth run at 100 projects.

An earlier attempt was discarded and rerun in full. Its warm-up build had no
run ID, so the first CI build saw a new variable and correctly asked the SDK
again. Real CI runs all have one.

All 34 reuse and 15 fallback cases passed. Four trees were built from saved
answers after moving to a longer path, then compared with `dotnet build`:

| Graph | Projects | Files written by the SDK | Different | Left out |
| --- | ---: | ---: | ---: | ---: |
| Layered, new commit | 19 | 606 | 0 | 37 |
| Layered, new commit | 59 | 3,928 | 0 | 117 |
| Two package versions | 19 | 588 | 0 | 37 |
| Flat, new commit | 100 | 2,598 | 0 | 199 |

**Not measured:** a real CI system, downloading the SDK, packages or saved
answers, a cold disk, or several machines.
[Decision 022](../decisions/022-portable-shapes.md).

## Saved shapes

Fresh builds including restore, empty output folders, and new build and
compiler processes. One untimed build saved the SDK's answers first. All
sources are still compiled. SDK 11.0.101, 5 runs each, order rotated each
round. Medians in seconds, with the range for saved. [Data](shapes-saved.csv).

| Graph | Projects | `dotnet build` | PGO off | Shapes | Saved shapes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Flat | 20 | 8.02 | 6.00 | 5.17 | **1.51** (1.27-1.58) |
| Layered | 59 | 20.62 | 13.55 | 9.30 | **2.15** (2.00-2.60) |
| Flat | 100 | 24.34 | 14.55 | 6.38 | **2.49** (2.02-2.51) |

Both shapes columns run with tiered PGO off. **Compare with PGO off for the
fairer gain: 5.9 times at 100 projects**, or 9.8 times against the default.
Checking and loading saved answers takes about 0.06-0.14 s. Compiling is
2.2 s of the 2.5 s at 100 projects.

The CSV calls the 59-project graph `layered,60`. Layered shapes was slower
here than in the section below (9.30 against 7.47 s). The machine is shared
and noisy, so compare within a row.

**Correctness.** All 23 reuse cases and 15 fallback cases passed. These
trees were also built from saved answers and compared file by file:

| Graph | Projects | Files written by the SDK | Different | Left out |
| --- | ---: | ---: | ---: | ---: |
| Layered, new commit | 19 | 606 | 0 | 37 |
| Layered, new commit | 59 | 3,928 | 0 | 117 |
| Two package versions | 19 | 588 | 0 | 37 |
| Flat, new commit | 100 | 2,598 | 0 | 199 |

**Not measured:** several machines, real repositories or 1,000 projects.
This version couldn't be reused in most CI. [The next one](#saved-shapes-in-ci)
removed that limit.
[Decision 021](../decisions/021-saved-shapes.md).

## Build shapes

Fresh builds including restore, empty output folders, and new build and
compiler processes. SDK 11.0.101. The order rotates each round. The clock
covers the whole command. Medians in seconds. [Data](shapes.csv).

| Graph | Projects | Runs | Stand-ins | `dotnet build` | PGO off | Shapes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Flat | 20 | 5 | 3 | 8.02 | 6.24 | 5.67 |
| Layered | 19 | 5 | 9 | 8.88 | 6.50 | 6.90 |
| Flat | 50 | 5 | 3 | 15.07 | 10.38 | 6.00 |
| Layered | 59 | 3 | 17 | 21.54 | 13.51 | 7.47 |
| Flat | 100 | 5 | 3 | 25.18 | 15.59 | 6.98 |

Shapes also runs with tiered PGO off. The machine is shared and noisy:
single runs of the same build differed by up to 1.6 times.

**Where the time goes.** At 100 projects, 3.9 s builds the stand-ins and
2.9 s compiles. Checking and deriving files takes about 0.2 s. From 20 to
100 flat projects the stand-in time stayed at 3.7-3.9 s, while compiling
grew from 1.9 to 2.9 s.

**Correctness.** One tree per row, built both ways at the same path:

| Graph | Projects | Stand-ins | Files written by the SDK | Different | Left out |
| --- | ---: | ---: | ---: | ---: | ---: |
| Flat | 5 | 3 | 123 | 0 | 9 |
| Flat | 100 | 3 | 2,498 | 0 | 199 |
| Layered | 19 | 9 | 587 | 0 | 37 |
| Layered | 59 | 17 | 3,869 | 0 | 117 |
| Two package versions | 19 | 16 | 588 | 0 | 37 |
| Two package versions | 59 | **56** | 3,870 | 0 | 117 |

The files left out are two kinds of binary cache that the SDK recreates.
All the others were compared. In every tree the next `dotnet build` rewrote no
assemblies and a later edit gave the right answer. File lists are compared
ignoring order. All 15 fallback, package and compile-error cases passed.

**Tried and rejected.** Warming the compiler while the SDK runs: 5.89
against 5.90 s at 50 projects (8 pairs) and 7.19 against 6.91 s at 100
(6 pairs). [Data](shapes-warmup.csv). The change isn't in the branch.
[Decision 020](../decisions/020-build-shapes.md).

## Tiered PGO

Stock SDK 11.0.101, ordinary `dotnet build` including restore, empty
output folders, new MSBuild and compiler processes. The only change is
`DOTNET_TieredPGO`. Four runs per cell, with the order alternated or
rotated. Medians in seconds.

| Projects | Default | PGO off | Change | Data |
| ---: | ---: | ---: | ---: | --- |
| 3 | 3.35 | 2.93 | -13% | [Scratch](tiering-scratch.csv) |
| 18 | 7.38 | 6.09 | -18% | Scratch |
| 50 | 15.10 | 9.41 | -38% | [Probe](tiering-fresh50.csv) |
| 102 | 25.44 | 16.56 | -35% | Scratch |

"Scratch" rows came from temporary shell scripts, since replaced by the
[probe](../Offline/Tiering.cs).

**Which process?** 102 projects, three runs each, medians in seconds:
default 23.3, off only in the compiler server 22.7, off only in MSBuild
17.6, off in both 15.8.

**Reused processes.** 50 projects: one fresh build, 12 with no changes,
then 6 shared-method edits. Seconds:

| Pass | All 19, default | All 19, PGO off | Mean of 9-19, default | Mean of 9-19, PGO off |
| --- | ---: | ---: | ---: | ---: |
| [Scratch 1](tiering-scratch.csv) | 82.5 | 77.6 | 2.83 | 3.59 |
| Scratch 2 | 83.9 | 72.8 | 2.72 | 3.50 |
| [Probe 1](tiering-warm50.csv) | 113.4 | 85.9 | 4.63 | 4.04 |
| Probe 2 | 98.6 | 85.5 | 3.88 | 3.96 |

The machine was slower during the probe passes, so compare within a row.
The late-build penalty appears in the scratch passes but not the probe
passes. Treat its size as unknown.

**Tried and rejected.** Profiling in optimized code took 15.3 s at 50
projects, no better than the default. [Decision 019](../decisions/019-tiered-pgo.md).

## Workspace compilation

Compiler work only, in one process: no restore, evaluation, targets,
copying or pipe. 1,000 assemblies from 1,000 one-line files. Four measured
pairs in alternating order after one warmup. [Data](workspace1000.csv).

| Median | Server request handler | Workspace |
| --- | ---: | ---: |
| Elapsed | 8.59 s | 4.78 s |
| CPU | 11.1 s | 6.2 s |
| Allocated | 2,739 MB | 2,107 MB |

The workspace won all four pairs, by 1.5 to 2.0 times. Every DLL,
reference assembly and PDB matched byte for byte, and the application
printed the right answer. [Smaller counts](workspace-scratch.csv), before
the `/parallel-` change, showed little difference at 1 and 10 assemblies.

**Cold is different.** The first 1,000-assembly workspace compile in a new
process took 17.6 and 19.5 s, or 7.7 and 9.5 s with tiered PGO off.
[Decision 018](../decisions/018-workspace-compilation.md).

## Resumable evaluation

[Run 1](resume.csv) and [run 2](resume-repeat.csv) used two fresh Linux
processes with SDK 11.0.101. Each case has eight measured pairs per process,
four in each order, excluding round zero. Times are medians in ms; each
control fully evaluates the graph. Percentages are medians of the 16
individual paired reductions, not ratios of column medians.

| Projects finished | Run 1 full to candidate | Run 2 full to candidate | Wins | Time saved | Allocations saved |
| --- | ---: | ---: | ---: | ---: | ---: |
| None | 283.2 to 250.1 | 346.1 to 314.2 | 13/16 | 8.9% | 12.4% |
| Entry only | 258.4 to 220.6 | 341.3 to 279.1 | 11/16 | 13.3% | 9.3% |
| All 18 | 247.3 to 260.1 | 304.0 to 256.4 | 11/16 | 5.1% | -0.2% |

**What changed.** Both timed paths invoke the same source-compiled
[evaluator](../decisions/017-resumable-evaluation.md) with fresh collections,
a shared context within each graph and an empty host instance per project.
They include graph construction and topological ordering. The candidate
then uses parallel workers to resume selected evaluations and close the
rest. That final phase alone took a median 0.18, 9.02 and 19.81 ms,
respectively. It is included in `total_ms`. The three cases have separate
controls: the entry-only case did not prove that resuming a project is
cheaper than discarding it. The all-project result is noisy and does
not establish a win when no work can be omitted.

**Memory.** `GC.GetTotalAllocatedBytes(true)` counts process-wide managed
allocations, not retained heap. In separate forced-GC samples, discovery
increased live managed bytes by 14.63 and 14.64 MB for the controls, 9.81
and 9.80 MB while suspended, and 12.95 and 12.40 MB after resuming all
projects (decimal MB, relative to each run's own baseline). Only two
observations, control first; caches and GC lifetimes can affect these
numbers. They do not establish peak RSS or memory use at 1,000 projects.

**Correctness outside the timer.** The [probe](../Offline/Resume.cs)
checks ordered items and metadata, properties, imports, edges, initial
targets and, where requested, defaults, registration counts, target names
and expanded hook order. An instrumented preflight compares against the
installed engine, checks pass events per evaluation ID and rejects second
use. It also matches an invalid imported `UsingTask` diagnostic, removes
the import and compares six real SDK query results per project after
full resumption, including custom metadata. No restore, compiler, deployment
or application startup. [Reproduce](../README.md#inspect-repeated-work-offline).

## Graph setup

[Run 1](graph.csv) and [run 2](graph-repeat.csv), separate Linux processes
using SDK 11.0.101. Each row below has eight measured pairs per process,
excluding warmup round 0. Medians in ms; wins count pairs across both
processes. Every control fully evaluates all 18 projects.

| Discovery case | Reused | Run 1 full → candidate | Run 2 full → candidate | Wins |
| --- | ---: | ---: | ---: | ---: |
| Stop after items, no reuse | 0 | 447.4 → 304.5 | 393.8 → 283.1 | 13/16 |
| Unchanged | 18 | 383.2 → 3.1 | 312.8 → 2.5 | 16/16 |
| Add/remove a globbed C# file | 17 | 351.7 → 83.0 | 331.7 → 62.7 | 16/16 |
| Add/remove an import with a reference and hook | 17 | 294.0 → 65.7 | 322.9 → 89.3 | 16/16 |
| Change shared props | 0 | 390.7 → 300.2 | 374.1 → 307.7 | 10/16 |

**Attribution.** The [probe](../Offline/GraphSetup.cs) times a fresh
collection, shared evaluation context, `ProjectGraph` and its lazy
topological sort. It merges overlapping `ProjectInstance.FromFile`
intervals before computing coverage. In the 80 full controls the median
coverage was 99.6%; the median time with no evaluation in flight was
1.44 ms. This does not isolate CPU usage, waits or concurrent edge work.
Times exclude process launch, writing the fixture, comparison and disposal.
This is a different clock from [project queries](#project-queries).

**First discovery.** The items-only path uses the installed engine's
partial evaluation API, not retained instances. The median of paired
reductions was 16.4% and 23.9%, not the ratio of column medians. Both
paths run in a warm process. No target execution, restore or compilation.
Partial discovery followed by a second full evaluation may cost more.

**Repeated discovery.** The remaining four cases share one in-memory
table per process. The first `unchanged` row in round 0 fills it from
scratch. Validation, lookup and updating the table are timed. Changing the
shared props forces every evaluation; there is no work-elimination claim
for that row. The variation even when neither side reuses anything is a
reason to avoid promising a precise speedup. The input set is bounded by
the generated fixture, not a general MSBuild cache.

Each round toggles the source and the reference import, then changes the
shared revision. ABBA order balances both edge counts (33 and 34).
Checks cover configured nodes, edges, selected items with metadata, target
names for full evaluations, and each specific change. [Reproduce](../README.md#inspect-repeated-work-offline)
· [Decision and clone defect](../decisions/016-graph-setup.md).

## Project queries

[First process](queries.csv) and [repeat](queries-repeat.csv), SDK 11.0.101
on Linux. Each process ran round 0 as warmup, then eight pairs per case,
alternating which implementation ran first. Medians in ms. Wins are
paired comparisons of the **total**. The last column is the median of
each candidate sample's graph setup time divided by its total.

| Graph / run | Stock requests | Table requests | Stock total | Table total | Wins | Setup share |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Plain / 1 | 234.8 | 135.4 | 782.5 | 633.7 | 8/8 | 74% |
| Plain / 2 | 227.5 | 136.2 | 813.8 | 779.0 | 7/8 | 72% |
| Hooks / 1 | 274.5 | 171.3 | 743.7 | 728.9 | 6/8 | 68% |
| Hooks / 2 | 253.4 | 174.1 | 799.5 | 656.0 | 7/8 | 72% |

**What changed.** The [driver](../Offline/Queries.cs) constructs a new
`ProjectCollection` and `ProjectGraph` per side. Both submit the same
six targets per project in dependency order to a single-node BuildManager.
Stock uses the installed SDK's nested MSBuild tasks, including any engine
cache hits. The candidate replaces those calls in memory with local reads
of the child target results. It drops manifest and content requests when
all graph dependencies returned empty lists. It still evaluates the task
conditions. There is no previous build plan or cross-run result cache.

| Per side, per graph | Stock nested MSBuild tasks | Candidate nested MSBuild tasks | Candidate read tasks | Returned items |
| --- | ---: | ---: | ---: | ---: |
| Plain | 69 | 0 | 35 | 68 |
| Hooks + one private edge | 68 | 0 | 68 | 151 |

All 32 measured pairs matched ordered item specs and custom metadata
across 108 target results per side. Neither path emitted warnings or
errors. The hooks add content before path assignment and a synthetic
native manifest before discovery. The probe checks that hook content
reaches the root but not the library whose reference has `Private=false`.
It does not copy files or validate a runtime. The graphs differ in both
content and edge metadata; don't interpret their difference as hook cost.

Setup covers collection creation, opening the common targets, candidate
rewriting and static graph creation. Requests include topological traversal,
host registration, target execution and collecting outputs. Total also
includes manager startup and `EndBuild`, not disposal, fixture generation,
comparison or process startup. Times varied substantially within a process.
Both variants use `BuildProjectReferences=false` (`GetTargetPath`, not
`Build`) and `SkipResolvePackageAssets=true`. Neither these totals nor the
69 calls are interchangeable with the earlier CLI measurements.
[Reproduce](../README.md#inspect-repeated-work-offline) · [Decision 015](../decisions/015-project-queries.md).

## Compiler fanout

**Keep the relinking experiment. Reject lookup-only pruning for production.**
One producer, 16 independent consumers, 50 C# files each. The
[probe](../Offline/Fanout.cs) runs the installed Roslyn compiler twice:
once for all consumers, once for the predicted subset, updating debug
records on the others. [Ten pairs per edit](fanout.csv), alternating
order, excluding round 0. Medians in milliseconds. Wins count individual
pairs, not the ratio of medians.

| Change | Recompile / relink | Changed method IL | Full | Selective | Wins |
| --- | ---: | ---: | ---: | ---: | ---: |
| Unused public method | 0 / 16 | 0 | 275.8 | 1.4 | 10/10 |
| Constant used in one library | 1 / 15 | 50 | 260.4 | 17.3 | 10/10 |
| Better `Add` for a collection initializer | 1 / 15 | 1 | 296.1 | 18.3 | 10/10 |
| Better overload of a method everyone calls | 16 / 0 | 800 | 273.3 | 249.3 | 4/10 |
| Constant used everywhere | 16 / 0 | 800 | 236.2 | 255.0 | 6/10 |

All 800 measured consumer comparisons matched on implementation DLL,
portable PDB, reference DLL and emit diagnostics. **460** used the
relinker. Each measured edit also executed 800 `Run` calls in an isolated
load context (40,000 total). We compared the implicit call's emitted
method, not its runtime side effects. Raw IL byte differences are a
description of this fixed-shape fixture, not a general equivalence test.

**Costs and noise.** SDK 11.0.101, Linux. Each scenario starts from the
same initial products. Both paths reuse parsed consumer trees and framework
metadata. Timings include creating the updated reference and consumer
compilations, emitting into memory, and on the selective path computing
the symbol difference and relinking. They exclude the initial build,
**113.3 ms** of one-time lookup indexing, producer compilation, verification,
disk I/O, SDK, and application startup. Warm process; no analyzer or generator
cost in the timed graph. The driver compilation reported CS1701 for Roslyn's
runtime references. Selective samples ranged from 0.8-3.3 ms for unused
methods and 138-440 ms for shared constants. No consistent gain when every
consumer recompiled. Don't extrapolate this to cold builds.

**The negative results matter.** The `Add` case had no `Add` token in any
consumer. Roslyn's bound invocation found the one affected library. A newly
preferred obsolete overload produced 800 CS0619 errors across the 16
predicted consumers. Separately, an incremental generator counted methods
on the producer. The unused addition changed its generated code despite
zero matching consumer lookups. The probe requires that counterexample.

In a separate direct `csc` check, an unused method addition matched both
on-disk DLL and PDB after in-memory relinking. Changing a consumed constant
matched the PDB **but not the DLL**. The comparison left the inputs
unchanged. [Try it on existing artifacts](../README.md#inspect-repeated-work-offline)
or read [Decision 014](../decisions/014-compiler-fanout.md).

## Sharing project setup

![Two independent candidates reuse reference uniqueness and target ordering, not project outputs.](../illustrations/shared-work.svg)

**Discovery.** The archived `--no-restore` [no-op](inputs-noop.csv) and
[shared edit](inputs-body.csv) binlogs gave the same counts for these
parameters. Each row below describes **one** log. The [census](../Offline/Census.cs)
includes item order and logged custom metadata. Missing events are not
empty lists. Identical inputs to one parameter do not imply equal results.

| Task input | Events | Items | Distinct lists |
| --- | ---: | ---: | ---: |
| ResolvePackageFileConflicts.References | 18 | 3,168 | 1 |
| ResolveAssemblyReference.Assemblies | 18 | 3,168 | 1 |
| ResolveAssemblyReference.AssemblyFiles | 17 | 33 | 2 |
| ProcessFrameworkReferences.KnownFrameworkReferences | 18 | 828 | 1 |
| ResolvePackageFileConflicts.PreferredPackages | 18 | 774 | 1 |

**SDK experiment.** [Eight fresh-process replays](conflict-replay.csv),
in execution order. Each replay ran all 18 conflict tasks serially against
one mock engine. `GC.GetAllocatedBytesForCurrentThread` around `Execute`
excludes log decoding, task construction and output hashing. Units below
are **bytes per 18 calls**, not peak memory, CPU or time.

| Input | First in pair | Control | Candidate | Fewer bytes |
| --- | --- | ---: | ---: | ---: |
| No-op | Control | 10,918,856 | 9,965,712 | 953,144 |
| No-op | Candidate | 10,925,048 | 9,971,904 | 953,144 |
| Body | Control | 10,949,672 | 9,971,904 | 977,768 |
| Body | Candidate | 10,918,856 | 9,965,712 | 953,144 |

Control `9fd875ccff` and [candidate](https://github.com/dotnet/sdk/commit/f852e42ac6d675e654a149a4fb4cf00ee0ea07f0)
used the corresponding conflict sources and common helpers compiled with
the installed SDK 11.0.101 compiler, English resource strings from the
repository and the same MSBuild/NuGet dependencies. These were isolated
assemblies, not redist builds. Both compilations emitted CS1701 for the
NuGet.Versioning runtime reference. All rows matched on the four ordered
output lists with custom metadata, 522 logged messages and zero warnings.
Separate probes checked changed `HintPath`, `Private`, aliases and a
same-name assembly collision. This does not validate all packages,
localizations, relative paths, .NET Framework or concurrent workers.

**MSBuild experiment.** In the archived profiles, target evaluation
accounted for 347 of 876 ms (no-op) and 321 of 889 ms (edit). Property
evaluation took 375 and 311 ms respectively. Both TSVs report 17 samples
in the total row. These are instrumented aggregate durations, not savings
available on the critical path.

Separately, the [evaluation probe](../Offline/TargetPlans.cs) used one
collection, 18 minimal C# projects, one outer restore evaluation, 18
inner restore evaluations and 18 build evaluations. No NuGet execution,
package graph or worker boundaries. It compiled the candidate ordering
class against the installed engine, **not the patched evaluator**.

| Evaluations | Plan matches after first | Declarations | Overrides | Active targets | Active with hooks |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 37 | 36 | 19,684 | 333 | 19,351 | 4,329 |

An extra evaluation after writing `obj/P0.csproj.nuget.g.targets` missed
the plan and saw the new target. A separate comparison with the old
linked-list algorithm matched 500 generated case/override sequences.
Real restore may use a different collection or process and rewrite imports.
The hit rate in ordinary builds is **unknown**.

[Run the probes](../README.md#inspect-repeated-work-offline) ·
[Decision and promotion gate](../decisions/013-shared-work.md)

## Ordinary build scheduler

**Keep testing, don't promote yet.** No FastBuild, migration, shared
output directory or pre-existing `bin`/`obj`. Each side ran `dotnet build
-mt` with implicit restore and real SDK targets, then launched the app and
checked its answer. [Decision 011](../decisions/011-scheduler.md) covers
the changes to queue searches and worker load accounting.

| Projects | Starting state | Pairs | Control build | Candidate build | Candidate faster |
| ---: | --- | ---: | ---: | ---: | ---: |
| 18 | Fresh tree, servers reusable | 6 | 2,248 ms | 1,542 ms | 5/6 |
| 200 | Fresh tree, servers reusable | 4 | 12,892 ms | 11,992 ms | 4/4 |
| 18 | Fresh tree and processes | 4 | 9,431 ms | 9,377 ms | 2/4 |
| 1,000 | Fresh tree and processes | 1 | 116,067 ms | 100,582 ms | 1/1 |

[Build timings](scheduler-first-use.csv) are medians, except the single
1,000-project pair. The 200-project median of within-pair reductions was
6.7%. The 18-project reusable-server control varied from 1.86 to 5.63 s;
the apparent gain did not repeat with cold processes. The 1,000-project
control ran first. Through verified exit it took 116.30 s vs 100.75 s;
all 7,997 `bin` files and promoted reference assemblies checked across
the two builds matched byte for byte. This misses the 40 s goal. These
small cohorts on a shared two-CPU Linux machine are not tail estimates.

**Where the work remains.** [Separate instrumented pairs](scheduler-work.csv)
on 18 projects had identical counts with and without the scheduler patch:

| Case | Evaluations | Project calls | Targets | Tasks | Csc |
| --- | ---: | ---: | ---: | ---: | ---: |
| First build including restore | 37 | 222 | 3,108 | 2,116 | 18 |
| First build after separate restore | 18 | 133 | 2,452 | 1,617 | 18 |
| No-op including restore | 37 | 222 | 3,108 | 2,005 | 0 |
| No-op without restore | 18 | 133 | 2,452 | 1,506 | 0 |
| Shared body edit without restore | 18 | 133 | 2,452 | 1,525 | 1 |

On the **control engine** alone, `-graphBuild` increased first-build
project calls from 222 to 239 without removing evaluations, tasks or
compilations. `RestoreUseStaticGraphEvaluation=true` brought the parent
logger down to 19 evaluations and 1,619 tasks, but `RestoreTaskEx` runs
restore separately. That is not evidence that the missing work disappeared.
Don't use instrumented single samples for speed comparisons.

**Reproduction.** The [paired driver](../README.md#compare-ordinary-builds)
alternated order by round. SDK 11.0.101 with matched local Release builds
of MSBuild [control](https://github.com/dotnet/msbuild/commit/a1502f3683db9d585fa432b98a3a539820aa5a08)
and [candidate](https://github.com/dotnet/msbuild/commit/366acf9f2d8894aff047f24c09efcf8018de06f9).
Only `Microsoft.Build.dll` differed (SHA-256 prefixes `7586065D0EA7`
and `03CE33AA44C3`). These are not timings of the shipping engine.
Use the default 800 generated library files and 18 projects, then
`--projects 200 --first-only` and `--projects 1000 --files 1000 --cold`.
`--cold` disables MSBuild server and node reuse and uses a unique compiler
pipe per build. It does not evict OS or package caches. No timing includes
output hashing. The paired CSVs here are extracts from captured command
output after the temporary files were lost. Blank fields were not retained.
No uninstrumented no-op or edit aggregate is inferred from partial rows.

## Ordinary SDK and MSBuild

**No general wall-time win demonstrated.** No compiler replay, grouping,
shared outputs or application changes. These are separate experiments.

**SDK task dispatch.** An [isolated target change](https://github.com/dotnet/sdk/commit/e533704526c6fab3f63d848eab996d378da3e721)
skips `GetPackageDirectory` for empty inputs. The [task](../../../src/Tasks/Microsoft.NET.Build.Tasks/GetPackageDirectory.cs)
would just return the empty array. `-clp:PerformanceSummary` on SDK
11.0.101 showed 10 to 1 calls per C#, VB or F# library, 10 to 5 on MVC,
and 20 to 6 on a console app with a library. On a private copy of the
repository's pinned SDK 12 bootstrap, the original target matched the
checkout baseline byte for byte. Replacing just this file took a net11.0
console from 10 to 5 calls. The targeting, app host, runtime and framework
reference item queries matched, as did all five published files after a
rebuild. The full SDK redist restore was blocked by NuGet audit feed
errors NU1900 and NU1905; these are isolated layout checks, not the SDK suite.

In a separate timing pair using the same 18-project command and Debug
control engine described below, the [guarded SDK](sdk-packs-guard.csv)
ran first, then the [control](sdk-control.csv). Median / p95 no-op was
1,299 / 2,312 ms versus 1,042 / 1,128 ms; body edit was 1,424 / 2,583 ms
versus 1,078 / 1,145 ms. Both matched 141 artifacts. The sequential runs
cannot isolate a small effect from warmup or machine drift. **Do not
promote:** the lower task count is real, but the developer waited longer.

**Server correctness.** Build a console project, run a build with
`-p:NetCoreRoot=<parent-of-project>/` and
`-p:NetCoreTargetingPackRoot=<actual-dotnet-root>/packs`, then build
normally on the same server. Change the console message and build normally
again. Stock SDK 11.0.101 skipped Csc and printed the previous message.
`MSBUILDUSESERVER=0` recovered the new answer. With the
[narrower registration](https://github.com/dotnet/msbuild/commit/a1502f3683db9d585fa432b98a3a539820aa5a08)
in the experimental engine, the edit invoked Csc once, the following
no-op zero times, and both runs printed the new message.

**[Batching analysis](https://github.com/dotnet/msbuild/commit/c4d7fd0ca73533f9abe5c106069f0a6dc6e079b7).**
Two private SDK 11.0.101 layouts on Linux, two
CPUs, local Debug builds of MSBuild based on `17f1463`, same classifier
change in both. Only `Microsoft.Build.dll` differed. From outside the
checkout with the appropriate SDK first on `PATH`, run
`dotnet IncrementalBuild.dll measure --baseline fresh --projects 18 --files 800 --rounds 10`.
This calls ordinary `dotnet build -mt`, with restore on first use and
`--no-restore` afterward. The control ran first. Both checked every answer
and matched 141 files against their own SDK Rebuild.

| Engine | First build (one sample) | No-op median / p95 | Body median / p95 |
| --- | ---: | ---: | ---: |
| [Control](engine-control.csv) | 2,996 ms | 1,066 / 1,952 ms | 1,157 / 1,409 ms |
| [Skip analysis when batching is impossible](engine-batching.csv) | 4,177 ms | 1,134 / 1,640 ms | 1,145 / 1,331 ms |

Median no-op regressed, body edits were nearly flat and both cohorts
warmed up substantially. At ten samples p95 is the maximum. Do not
promote this change or compare these Debug engines to release SDK numbers.
See [decision 010](../decisions/010-engine.md).

## Multi-project Blazor

Preview 3, SDK 11.0.101 on Linux x64, two CPUs. [The harness](../AppMatrix.cs)
adds a stock Blazor Server host and a package-backed Razor class library
to the [18-project workload](../Workload.cs), using its entry as a library.
The component renders the sum of calls into all 16 consumers of the shared
library. This is a generated application, not a production repository.
Run `apps --graph shared --rounds 10`, then add `--baseline`; repeat with
`component` and `constant`. Each pair ran session first, then ordinary
`dotnet build` (no restore on edits, no explicit `-mt`). Fresh workspace
per series, normal per-project outputs. Server and package caches may be warm.

Median / nearest-rank p95 ms, ten measured edits after one warmup, so
p95 is the maximum. Clock starts after writing the edit and stops at files
or the first correct response. No watcher delay or process shutdown.

| Edit | SDK build | Session build | SDK through HTTP | Session through HTTP | Session compilers |
| --- | ---: | ---: | ---: | ---: | ---: |
| Shared method | [1,244 / 1,534](graph-shared-sdk.csv) | [25 / 42](graph-shared-session.csv) | 1,709 / 2,058 | 705 / 799 | 1 |
| Razor component | [1,909 / 2,305](graph-component-sdk.csv) | [40 / 77](graph-component-session.csv) | 2,543 / 3,053 | 549 / 942 | 1 |
| Inlined constant | [1,787 / 2,414](graph-constant-sdk.csv) | [571 / 1,029](graph-constant-session.csv) | 2,258 / 3,029 | 1,028 / 2,089 | 20 |

First request through HTTP (one observation per series) ranged from
3.90-4.65 s for the SDK and 3.69-5.58 s for the session. No consistent
first-use win. Median session launch plus request time alone was 674 ms
for the shared edit, 512 ms for the component and 468 ms for the constant.
Treat variation in startup as noise, not an effect of which file changed.

The first attempt **did not accelerate**: preview 2 rejected the implicit
Blazor asset package when inspecting a graph with explicit library packages.
[Decision 009](../decisions/009-web.md) records the fix. All six completed
series checked every rendered answer and matched 225 files across the 20
projects against a deleted-output SDK Rebuild after the last edit. The six
manifest copies were independently checked against initial SDK bytes after
each edit. This tests optimized builds and fresh launches, not live updates.

## Web applications

SDK 11.0.101, Linux x64, two CPUs. Run `apps --packages --rounds 10`
and repeat with `--baseline`. [Session CSV](web-session.csv) and
[SDK CSV](web-sdk.csv). Both create unmodified templates with `--no-https`,
then edit the indicated source. Initial build includes restore; CLI warm
builds use `--no-restore`. Each launches a new process on loopback and
requires the specific changed response. Timers exclude writing the edit
and stopping the process. Initial request is a single observation. Warm
values are median / nearest-rank p95 in ms after one warmup; with ten
samples the p95 is the maximum. Sessions ran first; caches weren't cleared.

| Template and edit | First HTTP: SDK / session | SDK build | Session build | SDK through HTTP | Session through HTTP |
| --- | ---: | ---: | ---: | ---: | ---: |
| Minimal web, C# | 795 / 1,418 | 372 / 603 | 47 / 60 | 595 / 889 | 295 / 484 |
| Web API with OpenAPI, C# | 898 / 1,286 | 345 / 392 | 94 / 162 | 598 / 641 | 377 / 710 |
| MVC, view | 1,596 / 1,573 | 374 / 978 | 97 / 180 | 778 / 1,660 | 547 / 759 |
| Razor Pages, page | 1,300 / 1,555 | 378 / 539 | 83 / 195 | 784 / 1,145 | 506 / 725 |
| Blazor Server, component | 1,169 / 2,181 | 395 / 543 | 94 / 141 | 832 / 1,272 | 556 / 663 |

All 50 measured session edits used one hosted compiler, no fallback.
Nine artifacts per template (11 for OpenAPI) matched clean SDK builds.
Both static web asset manifests stayed byte-identical to the initial SDK
build throughout each series. They are not deterministic across Rebuild;
see [decision 009](../decisions/009-web.md). The OpenAPI response tail
regressed despite a faster build. Four of five first requests were slower.
These timings are neither save-to-answer nor live updates.

### Existing applications and package checks

The five template families above plus these five projects all used normal
SDK fallback in preview 1. All ten retained a plan in preview 2, using
`--packages` where needed. This is a targeted compatibility set, not a
random sample. For the following checks the sequence was SDK plan, no-op,
one compile, no-op, forced rebuild. Compare bin and promoted references
excluding the two volatile manifests. The library checks verify a changed
DLL and parity, not a rendered UI.

| Project | Change and observed result | Files matched |
| --- | --- | ---: |
| [Contoso Crafts](https://github.com/dotnet-presentations/ContosoCrafts/tree/323514467b39c833d24d7c6c7a4adfd6ea8a04d7/src) | `Pages/Index.cshtml`: `Home page` to `Catalog`; `/` rendered `Catalog - Contoso Crafts` | 9 |
| [Toll calculator](https://github.com/dotnet/samples/tree/0548526c92d9ade7f272bf53fbd9c04fc2618688/csharp/tutorials/patterns/finished/toll-calculator) | `CarFare` from 2 to 3; solo toll 3.50 | 7 |
| `dotnet new worker -n QueueService` | `Worker.cs` changed the running service's log message; 20 packages resolved | 31 |
| `dotnet new razorclasslib -n Components` | `Component1.razor` markup; 14 packages resolved | 4 |
| `dotnet new razorclasslib -n Pages --support-pages-and-views` | Razor page title | 4 |

The existing samples used isolated copies of the linked directories,
retargeted from `netcoreapp3.1` and `net8.0` respectively to `net11.0`.
The installed watcher also served a changed Razor page, rebuilt on CSS
change with a new endpoint manifest, stopped the stale app on a broken view
and recovered on repair. A Web API with central versions replanned when
either parent props file changed and replayed the intervening C# edit.

## Save to answer

18 projects, 802 sources, SDK 11.0.101, Linux x64, two CPUs, local ext4.
The [feedback harness](../Feedback.cs) starts a watcher on a new workspace,
atomically saves the shared method with a different return value each time
and waits for the exact expected console output. Times in ms, one initial
launch, one excluded warmup and 20 measured saves. All three series
matched 141 files against SDK Rebuild.

| Watcher | First answer | Save median | Save p95 |
| --- | ---: | ---: | ---: |
| [SDK watch, no Hot Reload](sdk-watch.csv) | 5,639 | 3,351 | 3,962 |
| [FastBuild, 100 ms quiet period](dev100.csv) | 2,990 | 143 | 181 |
| [FastBuild, 10 ms quiet period](dev10.csv) | 2,493 | 52 | 66 |

Reproduce the current pair with `measure --feedback --rounds 20`, then
add `--baseline watch`. Native filesystem notifications on both sides;
exclude the earlier SDK pilot that inherited polling. The older 100 ms
developer-loop sample was a separate pilot, not a paired control. The
shorter delay reduces the normal wait but cannot guarantee a slow save
has finished. Use ordinary atomic saves and avoid edits during builds.

This is not the same baseline as `dotnet build -mt` below. The app exits
between edits. The [SDK restart path](../../../src/Dotnet.Watch/dotnet-watch/Watch/DotNetWatcher.cs)
requests reevaluation on process exit, then waits for a change. Both
watchers launch a fresh process; neither exercises live updates. First
answer includes watcher startup but not tool installation or the outer
`dotnet fastbuild` command dispatch. The timer stops on output, not exit.
See [decision 007](../decisions/007-developer-loop.md).

## Concurrent replay

Installed tool, 18 projects, 802 sources, SDK 11.0.101, Linux x64, two CPUs,
local ext4. Default layout, 20 warm edits, median / p95 ms from request
through checked app exit. Each paired run used `measure --journal --hosted
--rounds 20 --edit api` (or `constant`, `body`), then added `--parallel`.

| Change | Serial | Two workers | Compilations / copies per edit |
| --- | ---: | ---: | ---: |
| Unused API | [338 / 354](serial-api.csv) | [283 / 479](parallel-api.csv) | 18 / 102 |
| Inlined constant | [337 / 351](serial-constant.csv) | [283 / 443](parallel-constant.csv) | 18 / 102 |
| Shared body | [54 / 118](serial-body.csv) | [36 / 44](parallel-body.csv) | 1 / 36 |

**Failed the gate.** Public edits improved 16% at the median, less than
20%, and p95 regressed 26-35%. Keep serial by default. The body edit can't
use two workers, so its difference is a warning about run-to-run variation,
not evidence for a parallel speedup. All six runs matched 141 artifacts.
`measure --check --projects 6 --files 12 --groups 2 --journal --hosted
--parallel` also exercises a broken consumer: don't deploy the failed
batch or compile the entry point, and recover on the next build.
See [decision 008](../decisions/008-parallel.md).

## Source grouping

Same 1,000-project input, 1,002 C# files and 998 calls from the entry point.
Linux x64, SDK 11.0.101, two CPUs, local ext4, journal + hosted compiler,
common output. Each first use is a single new workspace, including the
measured source migration. Warm values are median / p95 of 20 edits.
All times in ms through verified process exit. No reset of machine caches.

| Library groups | Projects built | Migration | First use | Shared body | Inlined constant | Files checked |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| [Unchanged](shared1000.csv) | 1,000 | 0 | 77,868 | 151 / 179 | not run | 4,003 |
| [1](g1.csv) | 3 | 121 | 1,490 | 54 / 60 | [409 / 660](g1-constant.csv) | 15 |
| [4](g4.csv) | 6 | 146 | 1,829 | 57 / 115 | not run | 27 |
| [8](g8.csv) | 10 | 154 | 2,266 | 54 / 109 | [318 / 627](g8-constant.csv) | 43 |
| [16](g16.csv) | 18 | 117 | 2,541 | 53 / 112 | not run | 75 |
| [32](g32.csv) | 34 | 114 | 3,955 | 52 / 86 | [1,406 / 2,559](g32-constant.csv) | 139 |

Run `measure --projects 1000 --files 1000 --journal --hosted --common-output
--rounds 20 --groups 8` and repeat with `--edit constant`. First-use and
migration columns come from the body series. Other processes on the shared
host were not isolated. The 32-group constant run was particularly noisy;
don't pick an optimum from this sweep. The original common-output series
predates this iteration. File parity is with a forced SDK rebuild of the
same migrated graph, **not** equality with the 1,000 original assemblies.
See [decision 006](../decisions/006-grouping.md).

### What if the changed method is inside a group?

`--edit library` changes the answer returned by the first library. This keeps
the reference assembly stable just like `body`, but the compiler has to emit
the containing group. Only one project compiles and only two files deploy in
each case. Same settings and 20 warm edits as above.

| Groups | First use through exit (ms) | Build median / p95 (ms) | Through exit median / p95 (ms) |
| ---: | ---: | ---: | ---: |
| [1](g1-library.csv) | 1,457 | 173 / 273 | 218 / 336 |
| [8](g8-library.csv) | 2,154 | 29 / 57 | 68 / 102 |
| [32](g32-library.csv) | 3,860 | 17 / 23 | 56 / 80 |

One big group gave the best first use and the worst local edit. **32 is
the only tested count passing both the 10-second first-use and the 100 ms
p95 gates for both kinds of body edit.** It had the worst constant result,
so this isn't a universal recommendation. Optimize the distribution of
edits, not just the number of projects.

## First use and warm use together

Fresh generated output trees, 18 projects, 802 sources, 20 warm pairs per
variant. SDK 11.0.101, Linux x64, two CPUs, local ext4. Milliseconds from
request through verified app exit. Initial numbers are single observations;
warm pairs are median / nearest-rank p95. Server and OS caches were not reset.

| Lifecycle | First request | No-op | Body edit |
| --- | ---: | ---: | ---: |
| [CLI -mt, restore on first use](fresh18.csv) | 1,926 | 648 / 911 | 677 / 1,077 |
| [Resident journal + hosted, default layout](resident18.csv) | 2,259 | 21.6 / 25.2 | 35.7 / 44.9 |

The session costs 332 ms more on first use in this sample. At these medians
one subsequent method edit saves 642 ms, enough to repay it. This is not a
claim about a cold machine. Both alternatives pay to launch the app. The
warm build-only body medians were 654 and 14.2 ms. Reproduce with `--baseline
fresh` and `--journal --hosted`, each with `--rounds 20`, then `report` on
the two CSVs. New files include workload metadata; automatic comparison
requires the same graph size, source count, SDK, edit and output layout.

## Developer feedback

20 measured rounds each, 18 projects, 802 sources, C# runner. Median / p95
ms; `through exit` includes starting `dotnet App.dll` and verifying output.
Each series verified the final artifact set against an SDK Rebuild.

| Edit / configuration | Build | Through exit | Compilers / files replaced per edit |
| --- | ---: | ---: | ---: |
| [Body, CLI -mt --no-restore](cs-mt.csv) | 655 / 702 | 679 / 725 | Not instrumented |
| [Body, hosted + journal](cs-body.csv) | 14.7 / 19.1 | 36.5 / 41.9 | 1 / 36 |
| [Body, same + common output](common18.csv) | 11.2 / 25.6 | 33.5 / 47.5 | 1 / 2 |
| [Unused public API, hosted + journal](cs-api.csv) | 315 / 540 | 338 / 579 | 18 / 102 |
| [Inlined constant, hosted + journal](cs-constant.csv) | 308 / 354 | 331 / 385 | 18 / 102 |

`0a0248b` hosted no-op median / p95: 0.19 / 0.22 ms versus 648 / 759 ms
for CLI. The hosted first request cost 2,311 ms versus 978 ms for **already
primed** CLI. At these medians, three subsequent body edits amortize that
difference even with CLI priming excluded. This does not measure clean CLI
startup. App launch now costs more than the median body build. Common
output reduced writes but **regressed p95** in this 18-project sample;
it is not a universal win. Both public edits still fan out: do not skip
compilation based on the apparent absence of callers.

### Materialization at scale

At `1ec6544`, `--journal --hosted --common-output --rounds 20`, same
project/file counts as the original scale series and a separately verified
SDK rebuild **using that layout**. Every shared edit deployed two files.

| Projects | Initial build | No-op | Body | Through exit | Files compared |
| ---: | ---: | ---: | ---: | ---: | ---: |
| [18](common18.csv) | 2,332 | 0.21 / 0.28 | 11 / 26 | 34 / 48 | 75 |
| [200](common200.csv) | 16,297 | 0.18 / 0.61 | 13 / 18 | 74 / 83 | 803 |
| [1,000](common1000.csv) | 74,421 | 0.21 / 0.31 | 16 / 33 | 148 / 178 | 4,003 |

At 1,000 projects, launching and executing the app now dominates feedback.
This workload actually calls a method in each library; this is not a
measurement of empty process startup. Keep the >70 s initial build visible.

We repeated both 1,000-project layouts sequentially with the same C# harness,
1,002 sources, 20 measured pairs, journal and hosted task. Both run the
same code. They intentionally provide **different file contracts**.

| Layout | Initial build | Body build | Body through exit | Writes/edit | Files compared |
| --- | ---: | ---: | ---: | ---: | ---: |
| [Per project](default1000.csv) | 74,890 | 184 / 227 | 313 / 405 | 2,000 | 7,997 |
| [Common](shared1000.csv) | 77,722 | 15.9 / 32.5 | 151 / 179 | 2 | 4,003 |

The 11.6x build improvement translates into only 2.1x through application
exit. The common layout's first request was slower, not faster. Single
first-use samples on a shared host cannot establish a cold regression.
These observations favor removing redundant materialization for large
fanout, not switching all SDK builds to a shared directory.

## Initial build-only hill climb

2026-12-29, Ubuntu x64, two visible CPUs, local ext4 under `/tmp`, SDK
11.0.101, MSBuild 18.12.4, Release driver, Debug app. Times are **median /
nearest-rank p95 in milliseconds**, excluding initialization and round 0.
Separate sequential runs on a shared machine; the tails are estimates, not
statistically stable thresholds. The earlier exploratory measurements on
the workspace filesystem are not the control for these numbers.

| Variant | Projects | Rounds | No-op | Shared body edit | Files compared |
| --- | ---: | ---: | ---: | ---: | ---: |
| [CLI -mt --no-restore](mt18.csv) | 18 | 25 | 643 / 862 | 668 / 1011 | 141 |
| [Full scan](scan18.csv) | 18 | 25 | 14 / 28 | 112 / 151 | 141 |
| [Journal](journal18.csv) | 18 | 25 | 0.16 / 0.55 | 67 / 79 | 141 |
| [Journal + hosted task](hosted18.csv) | 18 | 25 | 0.19 / 1.25 | 14 / 19 | 141 |
| [Full scan](scan200.csv) | 200 | 20 | 84 / 130 | 281 / 367 | 1,597 |
| [Journal](journal200.csv) | 200 | 20 | 0.23 / 3.36 | 110 / 161 | 1,597 |
| [Journal + hosted task](hosted200.csv) | 200 | 20 | 0.20 / 1.36 | 50 / 66 | 1,597 |
| [Journal](journal1000.csv) | 1,000 | 20 | 0.26 / 2.61 | 396 / 416 | 7,997 |
| [Journal + hosted task](hosted1000.csv) | 1,000 | 20 | 0.26 / 1.32 | 188 / 209 | 7,997 |
| [Journal](journal1.csv) | 1 | 25 | 0.18 / 2.31 | 199 / 327 | 7 |
| [Journal + hosted task](hosted1.csv) | 1 | 25 | 0.17 / 0.29 | 147 / 199 | 7 |

The first driver (`ccf5594`) met the 18-project gates but missed both at
200. The next experiment replaced whole-tree validation with a synchronous
change queue. Every 18-project warm body edit still runs Csc once and
replaces 36 DLL/PDB files. No-op requires no SDK or compiler process.
The journal session's first request took 2,248 ms, including SDK Rebuild.
Do not compare its warm request latency with a cold CLI launch as if both
had the same lifecycle. CLI row -1 is already primed by `dotnet build`.

At `52d4b02` journal validation brought 200 projects under both targets,
but the 1,000-project edit still took 416 ms at p95, replacing 2,000 files.
The flat project had a different bottleneck: one compiler invocation handles
all 802 sources. Hosting the SDK task and indexing output writes cut the
18-project edit median to 14 ms, with a small increase in no-op p95. The
first hosted request cost 2,793 ms. These are file builds, not live updates.

At `0d33985` the hosted configuration met both warm gates at all four scales.
The first requests for 1 / 18 / 200 / 1,000 projects took 0.76 / 2.79 /
17.21 / 78.80 seconds. **The first build is not solved.** The 1,000-project
run still copies 2,000 files per edit. It overlapped some tooling setup on
this shared host; repeated controlled runs are needed for small differences.

These first series used the original runner at `0d33985`. The replacement
[C# harness](../Benchmark.cs) includes session process creation inside the
initial timer and adds a separate time through application exit. See the
[lab instructions](../README.md).
The raw CSVs include launch/priming samples, driver-reported time, and
compiler and deployment counts when available. All sessions ran the app
after every request; final files were compared with forced SDK rebuilds.
Wall time excludes app launch and the comparison. The 1- and 18-project
layouts use the same 802 sources by count, with the entry point referencing
one generated class per library. Scaling changes the fan-out and entry point.
For 1,000 projects use `--projects 1000 --files 1000 --rounds 20` (1,002
sources); 200 projects use `--projects 200 --rounds 20` (802 sources).

## Attribution, not latency

**Offline replay of the expanded run.** The [paired profiler](../README.md#compare-runtime-profiles)
re-read the saved 18-project MSBuild summaries (`final18/msbuild`, not
the separate `diagnostics18/summary.json` pass below). These are different
edits, **not** a control/candidate speed comparison. No new build was run.

| Observation | No-op | Shared method edit |
| --- | ---: | ---: |
| CLI wall time | 1,225 ms | 1,207 ms |
| `ResolveProjectReferences` inclusive | 617 ms | 839 ms |
| `FindReferenceAssembliesForReferences` inclusive | 43 ms | 142 ms |
| `GenerateNETCompatibleDefineConstants` inclusive | 59 ms | 5 ms |
| `ResolveAssemblyReference` task inclusive | 85 ms | 38 ms |
| `Csc` task inclusive | 0 ms | 21 ms |

The reference traversal rose by 222 ms while the CLI finished 18 ms
sooner. This is why we [track wall time, child CPU and inclusive timings
separately](../decisions/012-paired-profiles.md). These samples cannot
establish a CPU bottleneck or the benefit of removing any one target.

The [expanded 15-pass run](diagnostics18/full-manifest.json) used
`dotnet-trace`, `dotnet-counters`, `dotnet-stack` and `dotnet-gcdump`
11.0.756701. Each private compiler pass logged 21 completed requests (one
warmup and 20 edits). During the [compiler perf pass](diagnostics18/compiler-perf.csv)
the [process deltas](diagnostics18/compiler-resources.json) were 200 ms CPU
for the driver and 830 ms for Roslyn. Their end working sets were 79 MB
and 198 MB. Timing the driver alone misses most of that CPU. The separate
[compiler counters](diagnostics18/compiler-runtime.csv) include GC and CPU.
Post-GC managed heaps after warmup and after 20 pairs were 0.96 and 1.20 MB
for the driver, 9.60 and 9.97 MB for the private compiler. Two snapshots
cannot establish a trend. These are not total working sets.

The ordinary CLI trace included `MSBuildClient.ReadPacketsLoop`: a profile
of the caller alone is not an engine profile. This prompted adding a
second no-op/edit pair with the MSBuild server disabled only for the traced
processes. Do not substitute these in-process traces for normal CLI timings.

Separate [diagnostic passes](diagnostics18/manifest.json) on 18 projects:

- [MSBuild](diagnostics18/summary.json) evaluated 18 projects and ran
  2,452 targets, 1,506 tasks and zero Csc calls on a no-op. A method edit
  ran 1,525 tasks and one Csc. The logger's inclusive times overlap.
- Across 20 warm pairs the [driver](diagnostics18/phases.csv) spent 221 ms
  in compilation (including the server round trip), 51 ms deploying and
  20 ms validating. Validation allocated 1.91 MB in the driver. Detection
  across all 40 requests took 3.7 ms. Profiling changes these costs.
- [strace](diagnostics18/syscalls.txt) counted 720 `copy_file_range` and
  720 `rename` calls, plus 720 failed `unlink` attempts. The independent
  [eBPF](diagnostics18/ebpf.txt) main-thread pass also observed 720 renames.
  That's 36 deployed files per edit for one changed project. Test changing
  the output contract before tuning the copy loop.
- [perf](diagnostics18/perf.csv) measured 243 ms driver task-clock.
  [Runtime counters](diagnostics18/runtime.csv) sampled a 77-81 MB working
  set, not a peak or total for all processes. EventPipe sampled stacks
  showed mostly waiting, including time between requests. Hardware cycles
  and instructions weren't available on this VM; no hardware PMU claim.

## Other approaches

- [BenchmarkDotNet deployment probes](micro/deployment.csv), `--inProcess
  --filter '*CopyAnd*' --job Short --invocationCount 2 --unrollFactor 1`.
  Release 10,240-byte DLL and 14,596-byte PDB from the checkout, destinations
  on local ext4. At fanout 1,000 reusing producer hashes instead of hashing
  each destination averaged 440 vs 555 ms and 1.41 vs 2.03 MB allocated.
  Three iterations, large variance and a different file source from the
  application benchmark. **Not adopted**: the timing is inconclusive and
  this would skip independent validation. See [methodology](../Micro/README.md).
- Initial manual compiler replay: 135 ms median with a known edit. Rejected
  as an acceptance measurement because it did not discover changes.
- On the earlier flat workload, Roslyn output caching reduced forced exact
  repeats from 519 to 356 ms; novel edits took 541 ms. Not the common case
  targeted here.
- Prior in-memory microbenchmark: 202 ms fresh emit, 164 ms after replacing
  a syntax tree, 14 ms for a known method delta applied to a live process.
  Not file builds. No live latency claim for this driver.
