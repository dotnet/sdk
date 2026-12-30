# Incremental build lab

Start with the [executive report](EXECUTIVE.md) for the goal, measured
progress, limitations and next decisions. The [architecture](ARCHITECTURE.md)
explains how the pieces work and where their code is, and the
[worked examples](EXAMPLES.md) follow one small solution through them. The
[roadmap](ROADMAP.md) lists what's needed before any of this is real, and
every shortcut taken so far.

FastBuild is an opt-in experiment for the edit/build/run loop. The unit of
work is a compiler invocation and its output copies, not a project build.
Installing it does not change `dotnet build` or project files. The separate
[SDK and engine experiments](results/README.md#ordinary-sdk-and-msbuild)
measure ordinary builds without FastBuild.

## Try FastBuild on your app

Use the installed .NET 11 SDK on Linux. No patched SDK, service installation
or project edits required. From the root of this branch:

```bash
lab="$PWD/benchmarks/IncrementalBuild"
cd "$(mktemp -d)" # avoid the SDK checkout's global.json
dotnet pack "$lab" -c Release -o "$PWD/feed" -p:ImportDirectoryBuildProps=false \
  -p:ImportDirectoryBuildTargets=false -p:ImportDirectoryPackagesProps=false
dotnet tool install IncrementalBuild.Lab@0.1.0-preview.3 --source "$PWD/feed" --tool-path "$PWD/tools"
export PATH="$PWD/tools:$PATH"
dotnet fastbuild dev /path/to/App.csproj --watch --run
```

If you already have the `.nupkg`, use its containing directory as `--source`
and start at `dotnet tool install`. Use a fresh private tools directory. This
is not a package on NuGet.org. To try a known supported app, run these in
the same shell instead of the last line:

```bash
dotnet new console -o Demo
cd Demo
dotnet fastbuild dev --watch --run
```

Change the message in `Program.cs` and save. Look for **Fast compile** and
the new message. The first request is an SDK Rebuild. `--watch` triggers
rebuilds on local project/source changes. `--run` starts a new application
process, **not** Hot Reload. It gets no stdin, launch profile or arguments;
the session stops its direct child on failure, restart or exit. Use Ctrl+C
to stop watching. Omit `--run` for a library. Omit `--watch` for manual
builds: Enter rebuilds, `q` quits. Linux uses the journal by default; use
`--scan` to hash every file on each request. Both use the hosted compiler
when the selected SDK matches.

For an ASP.NET Core application, set the environment and listener directly.
For example, from the directory containing a Razor Pages or MVC project:

```bash
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5189 \
  dotnet fastbuild dev --watch --run --packages
```

Open the URL, change a view and refresh after **Fast compile**. Supported
edits include existing `.cs`, `.cshtml` and `.razor` compiler inputs. Adding
or removing files, editing `wwwroot`, scoped CSS, or changing configuration
requires the SDK to regenerate the plan and static assets. The watcher
monitors project folders and [specific ancestor inputs](BuildPlan.cs).
Simple [shared compiler settings and central versions](SharedSettings.cs)
are accepted. Conditional properties, arbitrary imports, custom targets and
multi-targeting are not. `--common-output` is for plain SDK projects only.

**SDK fallback** or **no plan** means there is no acceleration or automatic
launch. Restart for changes outside the watched inputs. For unsupported
apps, use `dotnet watch` instead. Use an isolated checkout: the initial
Rebuild replaces Debug outputs. Don't build into them concurrently from an IDE.

`--packages` opts into [managed NuGet package inspection](PackageInputs.cs)
in the normal output layout. Use literal versions (direct or central) and an immutable,
trusted external package cache. Restore must select the requested versions.
All projects' assets must pass inspection, including transitive dependencies.
Unknown package build hooks, generators, analyzers, content and native assets
aren't supported. The reviewed exceptions are pinned to the NuGet content
hashes used by .NET SDK 11.0.101's Web API, Razor component library, Blazor
and Worker templates. The SDK's own implicit Blazor assets package is
checked even without `--packages`. An update may disable replay. Restart
after changes to package sources, resolution or cache.

## Run the experiments

Use a stock .NET 11 SDK on Linux. From the SDK checkout:

```bash
lab="$PWD/benchmarks/IncrementalBuild"
cd "$(mktemp -d)" # select the installed SDK, not the checkout's global.json
dotnet build "$lab" -c Release -p:ImportDirectoryBuildProps=false \
  -p:ImportDirectoryBuildTargets=false -p:ImportDirectoryPackagesProps=false
driver="$lab/bin/Release/net11.0/IncrementalBuild.dll"
dotnet "$driver" apps --packages --rounds 10 > web-session.csv
dotnet "$driver" apps --packages --rounds 10 --baseline > web-sdk.csv
for edit in shared component constant; do
  dotnet "$driver" apps --graph "$edit" --rounds 10 > "graph-$edit-session.csv"
  dotnet "$driver" apps --graph "$edit" --rounds 10 --baseline > "graph-$edit-sdk.csv"
done
dotnet "$driver" measure --check --projects 4 --files 12 --journal --hosted
dotnet "$driver" measure --rounds 25 > session.csv
dotnet "$driver" measure --journal --rounds 25 > journal.csv
dotnet "$driver" measure --journal --hosted --rounds 25 > hosted.csv
dotnet "$driver" measure --rounds 25 --baseline mt > msbuild.csv
dotnet "$driver" measure --rounds 25 --baseline fresh > fresh.csv
dotnet "$driver" measure --journal --hosted --edit constant > constant.csv
dotnet "$driver" measure --journal --hosted --edit api > api.csv
dotnet "$driver" measure --journal --hosted --edit api --parallel > parallel.csv
dotnet "$driver" measure --projects 1000 --files 1000 --groups 8 --journal --hosted --common-output > grouped.csv
dotnet "$driver" measure --journal --hosted --common-output > common.csv
dotnet "$driver" report fresh.csv hosted.csv common.csv api.csv constant.csv
dotnet "$driver" measure --feedback --rounds 20 > saves.csv
dotnet "$driver" measure --feedback --baseline watch --rounds 20 > restarts.csv
dotnet "$driver" /absolute/path/to/App.csproj --journal --hosted
```

Type `build` for the initial SDK Rebuild and again after each edit. Type
`quit` or close stdin to dispose the private plan. One JSON line per request
on stdout; read `ExitCode` for build success. Diagnostics go to stderr.
`planned` used the SDK, `noop` and `compile` skipped project builds, `fallback` ran an
ordinary SDK build. Compiler failure discards the plan. A subsequent request
must rebuild. Deployment replaces individual files, not the entire tree
atomically. Do not consume outputs until a successful response.

Use a **trusted, isolated, single-writer workspace**, not a production build.
The contract is runnable Debug files for local SDK console, library,
ASP.NET Core Web, Razor and Worker projects with ordinary project references,
one directory per project, default output layout, no unreviewed packages,
custom imports, embedded resources or build extensions.
`ProjectGraph.cs` lists the supported XML subset. Unsupported project syntax
or unsupported Directory.Build customizations use normal builds. Do not change the SDK,
Git revision, host environment, user-level configuration or installed packs
within a session. Restart the process when these change. Concurrent edits
during a request, nonstandard filesystems, hard links, publishing, analysis
reports and faithful replay of prior warnings on no-ops are out of scope.
No persistent cache or shared endpoint.

Default validation reads file contents. `--journal` opts into Linux x64/arm64
inotify on local filesystems. Use only with ordinary writes or atomic saves
(no mmap writes, links, mount changes, network or virtualized shares).
`Journal` in the response reports whether it is active. Registration failure
uses full scans; queue loss or directory changes force a fresh plan.

`--hosted` runs the SDK's Csc task directly in the driver,
instead of launching a compiler client process for each affected project.
Both paths use shared compilation. `Hosted` reports which path was selected.
Use the SDK version that built the driver; a different compiler path falls
back to the external client. `--parallel` experiments with two concurrent
hosted Csc tasks on independent projects with separate working directories.
The default is serial. A failed batch is not deployed.

`--common-output` changes the requested files. The app and its dependencies
share **one** `<entry folder>/bin/BuildLab/` directory, not independent
per-project output trees. Use a fresh isolated graph with one framework
and unique names. Only consume the shared directory. The ordinary Debug
trees, if present, are not maintained. An unsupported graph is an error in
this mode, not a successful build with a different layout. The CLI control
and forced rebuild accept the same option. Compare like layouts.

`dotnet fastbuild group App/App.csproj ../grouped 8` copies a simple graph
into a new directory. It expects sibling, source-only SDK projects with
only TargetFramework, optional OutputType and direct App -> libraries ->
shared references. Review the result: **assembly identities change**. Edits
are not synchronized between the two trees. `measure --groups N` applies
that migration to generated inputs; `original_projects` records input size,
`projects` counts compiled projects. `migration_ms` is metadata repeated on
each row, charged only to the initial request.

`measure --feedback` is a separate Linux watch scorecard. It times atomic
save through the expected console answer, including watcher delay, build
and fresh process startup. `--baseline watch` runs `dotnet watch` without
Hot Reload. Both use native notifications. Its standalone CSV isn't a
`report` input. Round -1 includes startup, 0 is warmup. The 200 ms pause
between saves is outside the timer; output is withheld until SDK parity.

The [web matrix](AppMatrix.cs) uses five real SDK templates on Linux.
`--packages` keeps the default Web API OpenAPI dependency; omit it for
`--no-openapi`. Alternatively, `--graph` creates a Blazor server, a
package-backed Razor component library and the 18-project C# workload
with its console entry converted to a library. It implicitly enables
package replay. Edit the shared method (`shared`), library markup
(`component`) or an inlined value (`constant`). Each edit must produce a
new marker in a loopback HTTP response. The build timer ends before launch.
The second timer includes
startup and the first response. Both exclude editing, verification against
a clean build and process shutdown. Warm medians and p95 go to stderr;
the raw CSV on stdout is separate from `report`.

The [C# harness](Benchmark.cs) generates a fresh temporary workspace. Timings include request
and reply over stdin/stdout; sample -1 includes session startup, sample 0
warms up the edit loop, positive rounds count toward nearest-rank p95.
Each request runs the resulting app outside the build timer. The final files under
bin and promoted reference assemblies are compared against SDK Rebuild.
`--baseline default` and `--baseline mt` exclude restore after setup;
`--baseline restore` includes implicit restore with `-mt`. All three are
primed first. `--baseline fresh` measures the initial `-mt` build including
restore on an empty output tree, then `-mt --no-restore` for warm requests.
The machine's compiler server, package and OS caches may be warm. Baselines launch
the CLI per request, not an in-process engine. `--projects 1` uses one flat
project. Use `--files` to change the number of generated library files.
`--edit body` (default) changes the shared producer; `library` changes
the first library method called by the app, inside a group if migrated.
`api` changes an unused public method name and `constant` changes an
inlined value. Each is a separate run.
`wall_ms` ends at the build response. `through_run_ms` starts at the same
instant and ends after launching the app with `dotnet`, waiting for exit
and checking its answer. Neither includes writing the edit.
CSV rows include file count, layout, variant, requested rounds and SDK.
The last row is emitted only after parity succeeds. `report` rejects incomplete
current-format runs and pairs sessions with the first CLI control matching
the workload, layout and SDK. It can read the older seven- and eight-column
files, but won't infer missing controls or calculate break-even for them.

## Compare ordinary builds

Run source investigations in parallel, **not the benchmarks**. `paired`,
`measure` and `apps` share a [per-user lock](BenchmarkGuard.cs) across
terminals. On Linux they check the root filesystem before starting and
at work boundaries, refusing to proceed below 3 GiB free. This is not a
reservation or an interrupt for an already running build. Before a large
build or restore, check `df -h /` and allow for peak scratch usage **above**
the floor. A virtual checkout's reported free space can be misleading.
Keep at most one private SDK tree on constrained machines. Use the same
host twice for switch comparisons; defer engine comparisons if matched
hosts aren't available. Never patch a shared installation.

The [paired runner](PairedBuilds.cs) uses two explicit `dotnet` executable
paths. It does not use the FastBuild session. Use matching SDK versions and
isolated layouts; don't replace binaries beneath running servers. After
building the driver above:

```bash
dotnet "$driver" paired "$control" "$candidate" --rounds 6 > lifecycle.csv
dotnet "$driver" paired "$control" "$candidate" --rounds 4 --projects 200 --first-only > fresh-200.csv
dotnet "$driver" paired "$control" "$candidate" --rounds 4 --cold > cold.csv
dotnet "$driver" paired "$control" "$candidate" --rounds 1 --diagnostics > work.csv
dotnet "$driver" paired "$control" "$control" --mode graph --first-only > graph.csv
dotnet "$driver" paired "$control" "$control" --mode static-restore --first-only > restore.csv
```

Each round alternates which host goes first. Recreate sources at the same
absolute path without `bin` or `obj` between hosts so PDBs can be compared.
`fresh` times build including restore. Start over with only an untimed
restore for `restored`, then measure no-op with and without implicit
restore, and a shared body edit without restore. `--first-only` stops
after the first build per host. `--cold` also stops there, disables MSBuild
server and worker reuse and gives each build a new Roslyn pipe. Compiler
startup is timed; private server shutdown isn't. OS and package caches can
still be warm. No switches flush shared caches or stop shared servers.

`--mode mt` (default) passes `-mt` on both sides. `--mode default` leaves
threading to the SDK. `graph` and `static-restore` compare `-mt` with
`-mt -graphBuild` or `-mt -p:RestoreUseStaticGraphEvaluation=true` on
the second **variant**, not necessarily the second execution. Use the
same host twice for switch comparisons. `--diagnostics` adds MSBuild
performance summaries and checks compiler counts; keep these rows separate
from timings. They count only work visible to the parent logger.

Every timed build runs the app, checks its answer and hashes all `bin`
files and promoted reference assemblies outside the build timer. The two
hosts must agree byte for byte at each source revision, and no-op and
restored outputs must match the fresh build. Only complete pairs are
printed. This CSV includes engine hashes and uses its own schema, not
`report`'s session format.

### Compare runtime profiles

For a diagnostic pass, add `--profile` with a **new file**. For example,
to isolate the graph switch with a single SDK:

```bash
dotnet "$driver" paired "$control" "$control" --mode graph --rounds 4 \
  --profile graph.jsonl > graph-instrumented.csv
```

After each verified round, stderr shows control and candidate wall time
for the build and application separately, build child CPU where available,
and the three largest inclusive time changes for targets and tasks. A
positive delta means more time or more calls in the candidate, regardless
of execution order. Each JSON line contains both sides, including every
target/task row, engine hashes and the runtime result timings. The runner
flushes the line before starting another round. No raw binlogs or traces
are needed for this pass.

`--profile` implies `--diagnostics`, disables MSBuild server and worker
reuse, and leaves compiler sharing unchanged unless you request `--cold`.
On 64-bit Linux [child CPU](ChildCpu.cs) is the kernel's user + system
time for children the driver waited for, including descendants they
waited for. It excludes persistent servers, notably Roslyn; on other
platforms the CPU fields are null. Application wall time includes launch,
output checking and exit. Target/task times include nested and overlapping
work, including waits. **Do not sum them or call them CPU savings.**
Use the [separate collectors](#explain-where-time-went) for attribution,
then rerun without instrumentation to decide whether the change helped.

## Inspect repeated work offline

The [offline probes](Offline/probe.sh) use the installed compiler and
MSBuild directly. Except where noted, they do not restore or run the
`Build` target. None change the FastBuild package. Linux example from the repo root, with the SDK,
reference pack and runtime from the same installation:

```bash
probe=benchmarks/IncrementalBuild/Offline/probe.sh
sdk=/usr/share/dotnet/sdk/11.0.101
ref=/usr/share/dotnet/packs/Microsoft.NETCore.App.Ref/11.0.1/ref/net11.0
log=/absolute/path/to/build.binlog
bash "$probe" "$sdk" "$ref" census "$log" \
  ResolvePackageFileConflicts.References ResolveAssemblyReference.AssemblyFiles
bash "$probe" "$sdk" "$ref" conflicts /path/to/Microsoft.NET.Build.Tasks.dll "$log"
bash "$probe" "$sdk" "$ref" plans /path/to/msbuild 18
bash "$probe" "$sdk" "$ref" queries 16 8 > queries.csv
bash "$probe" "$sdk" "$ref" graph 16 8 > graph.csv
bash "$probe" "$sdk" "$ref" fanout 10 > fanout.csv
bash "$probe" "$sdk" "$ref" verify-relink before/ref/Producer.dll after/ref/Producer.dll \
  before/Consumer.dll after/Consumer.dll
```

- [Census](Offline/Census.cs) counts logged parameter events, items and
  distinct ordered lists. Omit names to include all recorded inputs.
  It fingerprints item identities and sorted custom metadata, not file
  contents or unlogged inputs. It stops above 100,000 distinct lists per
  parameter. Treat binlogs and task names as private.
- [Conflicts](Offline/Conflicts.cs) **executes the supplied task assembly**
  with recorded inputs. Use only trusted local logs and binaries. Use the
  original machine with unchanged absolute file paths; the mock engine
  does not reconstruct project-relative paths or missing files. Compare
  both hashes and counts across variants before comparing allocation.
  Run once per binary and log, reversing order on the next pair.
- [Plans](Offline/TargetPlans.cs) needs the [MSBuild candidate source](https://github.com/dotnet/msbuild/tree/a4a2b143970c393432d79a87ccaf2895ee56bcb4).
  It runs the candidate plan on the installed evaluator's declarations,
  checks override order, then adds a generated import and requires a miss.
  It runs no targets. Use small counts: projects live in one collection.
- [Queries](Offline/Queries.cs) takes the number of middle libraries (at
  least two) and measured rounds. It runs real project-reference and content
  targets on temporary SDK projects, not your checkout. Each round runs a
  plain graph and one with hooks in both modes. The candidate changes the
  imported targets in memory only. [Measurements and limits](results/README.md#project-queries).
- [Graph](Offline/GraphSetup.cs) takes the same width and round count.
  It needs an MSBuild with `ProjectOptions.EvaluationStage`. It measures
  discovery and topological ordering only. It compares full evaluation
  with stopping after items and with retaining read-only instances across
  edits in the generated workspace. Use multiples of four rounds to
  balance order and graph shape. [Results](results/README.md#graph-setup).
- [Resume](Offline/Resume.cs) needs the [MSBuild checkpoint branch](https://github.com/dotnet/msbuild/tree/7a10bd82795745adff54d6977ba6b94ec0ad2da2)
  including its parent commit and the SDK-matched `Evaluator.cs`. The
  launcher applies the evaluator diff with `git merge-file` in a scratch
  directory and compiles a temporary engine test assembly using the
  repository's test key. Use trusted source only. This does not replace
  the installed engine or test the new `ProjectInstance` factory.
  [Results](results/README.md#resumable-evaluation).

  ```bash
  engine=/absolute/path/to/msbuild
  src=$(mktemp)
  gh api 'repos/dotnet/dotnet/contents/src/msbuild/src/Build/Evaluation/Evaluator.cs?ref=d203efbcc95e6e682202de9bfe890a1bfd20a3f9' \
    -H 'Accept: application/vnd.github.raw+json' > "$src" &&
    echo "61d65f766e9d2b58ab8de217962809061c2e3924b898ad5a39812f2f24dd494f  $src" | sha256sum -c - &&
    bash "$probe" "$sdk" "$ref" resume "$engine" "$src" 16 8 > resume.csv
  rm -f "$src"
  ```
- [Tiering](Offline/Tiering.cs) runs ordinary `dotnet build` commands on
  generated projects with different JIT settings. Unlike the other probes,
  it restores and builds. Arguments: `fresh` or `warm`, project count,
  rounds, and any of `on,off,msbuild-off,compiler-off,optimized`. It uses
  private build and compiler servers and shuts them down.
  [Results](results/README.md#tiered-pgo).

  ```bash
  bash "$probe" "$sdk" "$ref" tiering fresh 50 4 on,off > tiering.csv
  ```
- [Shapes](Offline/Shapes.cs) runs the SDK once per kind of project and
  derives the rest. The [check](Offline/ShapesCheck.cs) compares it with an
  ordinary build (parity), tests irregular projects (fallback) or times
  both. Graphs are flat, layered or packages. Linux only. Don't use it on a
  tree you can't recreate. [Results](results/README.md#build-shapes).

  ```bash
  bash "$probe" "$sdk" "$ref" shapes check parity layered 60
  bash "$probe" "$sdk" "$ref" shapes check fallback
  bash "$probe" "$sdk" "$ref" shapes check time flat 100 5 stock,pgo-off,shapes > shapes.csv
  bash "$probe" "$sdk" "$ref" shapes build /absolute/path/to/App.csproj
  ```

  Set `SHAPES_CACHE` to a folder to [save the SDK's answers](Offline/ShapeCache.cs)
  and reuse them. The `saved` check changes one input at a time.
  `shapes-ci` also changes the folder, commit and run ID before each build.
  [Results](results/README.md#saved-shapes-in-ci).

  ```bash
  bash "$probe" "$sdk" "$ref" shapes check saved
  bash "$probe" "$sdk" "$ref" shapes check parity layered-git 60 saved
  bash "$probe" "$sdk" "$ref" shapes check time flat 100 5 stock,pgo-off,shapes,shapes-saved > saved.csv
  bash "$probe" "$sdk" "$ref" shapes check time flat-git 100 5 stock,pgo-off,shapes,shapes-ci > ci.csv
  ```
- [Workspace](Offline/Workspace.cs) compiles the same files as one or many
  assemblies. It captures command lines from a small SDK build first.
  Arguments: assembly counts, file count, rounds and modes. It fails if
  any output differs. [Results](results/README.md#workspace-compilation).

  ```bash
  bash "$probe" "$sdk" "$ref" workspace 1,1000 1000 4 server,workspace > workspace.csv
  ```
- [Fanout](Offline/Fanout.cs) compares full and selective in-memory
  Roslyn compilation of 16 libraries. Round zero is warmup. It checks
  exact binaries, diagnostics and runtime values, and includes an expected
  counterexample to lookup-only pruning. [Results](results/README.md#compiler-fanout).
- [Verify-relink](Offline/VerifyRelink.cs) compares **your existing artifacts**
  without loading them as code or writing them. Supply the actual producer
  references passed to Csc and the consumer DLLs with adjacent portable
  PDBs. Save both versions from the same build path, with one changed
  dependency. Use trusted, unsigned deterministic outputs with SHA256
  external PDBs. Exit 0 means both files match, 1 means a mismatch and 2
  means no usable comparison. This does not check diagnostics or establish
  whether a future compilation can be skipped.

See [what these probes establish](results/README.md#sharing-project-setup).

## Explain where time went

Run profiles separately from the scorecard. Use a **new local directory**
outside the checkout. Raw traces, logs and binlogs may include local paths,
environment and project data. Don't publish them. Install the managed tools
in a private directory if needed (the examples used version `11.0.756701`).
The Linux tools are separate OS packages: `perf`, `strace` and `bpftrace`.

```bash
for tool in dotnet-trace dotnet-counters dotnet-gcdump dotnet-stack; do
  dotnet tool install "$tool" --tool-path "$PWD/tools" --version 11.0.756701 --allow-roll-forward
done
export PATH="$PWD/tools:$PATH"
dotnet "$driver" measure --journal --hosted --profile "$PWD/profiles" --rounds 20
dotnet-trace report profiles/msbuild-trace/noop.nettrace topN
dotnet-trace report profiles/msbuild-trace/body.nettrace topN
dotnet-trace report profiles/msbuild-trace/engine-body.nettrace topN --inclusive -n 100
dotnet-trace report profiles/trace/process.nettrace topN
dotnet-trace report profiles/compiler-trace/process.nettrace topN
dotnet "$driver" measure --journal --hosted --profile "$PWD/large" \
  --projects 200 --rounds 20 --collect phases,msbuild
```

`--collect` defaults to all applicable rows below. Each runs separately, **not** as
simultaneous probes. The [collector](Diagnostics.cs) starts fresh sessions
against the same generated source tree; the MSBuild pass uses the CLI
instead. `manifest.json` records settings and pass status. A missing tool,
denied attach or empty capture fails the run after attempting other passes.
Use `--collect` to request only available tools. No privilege escalation,
host-wide perf recording or automatic installation.

| Pass | Output and scope |
| --- | --- |
| `phases` | `timeline.json` for a local Chrome trace viewer. Request, planning, compilation, reference check, deployment and validation with driver allocation deltas. |
| `msbuild` | `-mt --no-restore` no-op and edit after priming: binlogs, evaluation TSVs, performance summaries and [aggregate counts](MSBuildDiagnostics.cs). Durations overlap. |
| `msbuild-trace` | `dotnet-trace collect -- dotnet build ...` for primed CLI no-op and body edit, then `engine-` repeats with `MSBUILDUSESERVER=0` scoped to those children. Includes managed startup, does not follow child processes. |
| `trace` | `dotnet-trace` 11: sampled thread time and runtime events, including waits. Not CPU percentages. |
| `counters` | `dotnet-counters` 11: `System.Runtime` CSV at one-second intervals. Use enough rounds to cover several samples. |
| `heap` | `dotnet-gcdump` snapshots and type reports after warmup and after the last edit. Forces GC. Not a measure of allocation rate or peak memory. |
| `stack` | `dotnet-stack report` launched concurrently with the first edit. Short compiles may finish before capture; use `trace` for repeated sampling. |
| `perf` | Linux `perf stat`: task-clock, context switches, migrations and faults. No hardware PMU required. |
| `strace` | Linux `strace -f -c` syscall aggregate, not filenames. Expect large perturbation. |
| `ebpf` | Linux `bpftrace`: open/read/write/rename/unlink entry counts on the driver's uniquely labeled main thread, not all threads. Requires syscall tracepoints and BPF permission. |
| `compiler-trace`, `compiler-counters`, `compiler-heap`, `compiler-stack`, `compiler-perf` | With `--hosted` only: the corresponding managed and perf probes on a [private Roslyn process](ProfileCompiler.cs). |

Put requested tools on `PATH`. Continuous session probes attach to **our
warm driver** or, with `compiler-`, its dedicated compiler after the first
edit. They include idle time during app verification and shutdown work.
Neither includes SDK startup or application process activity. `resources.json`
records process CPU deltas across the warm pairs and end-of-loop working
sets (not peaks). Compiler fields are null outside the private-server passes.
The compiler probes require .NET 11's named server and log support. They
check that warmup and every edit reached that server and issue a scoped
shutdown. No other server is profiled or shut down. A logged private server
is not the same workload as the normal shared compiler. Do not sum independent
passes or substitute them for uninstrumented wall time. For narrow
implementation questions use [BenchmarkDotNet](Micro/README.md); remeasure
the complete workflow before accepting an optimization.

## Scorecard

| Gate | Acceptance criterion |
| --- | --- |
| Correctness | Run the changed app and compare deployed files with a forced SDK rebuild. No stale success after an error, preserved timestamp, or missing output. |
| Warm no-op | p95 under 100 ms, including change detection; zero project evaluations, targets and compilers. |
| Shared method body | p95 under 300 ms including deployment; one compile, unchanged consumer binaries. |
| Public contract | Never skip a necessary consumer compilation. Test an inlined constant separately from an unused public method. |
| Scale | Compare 1, 18, 200 and 1,000 projects. Record cold cost separately from warm requests and measure the cost of validation. |
| Developer feedback | Measure request through verified application exit, including launch. Track first use and break-even separately; don't optimize a compiler benchmark at the expense of this path. |
| Work amplification | Count compilations, deployed files and SDK tasks per edit class. Keep full-file and live-update contracts separate. |
| Live process (future) | p95 under 50 ms for supported edits; never substitute a live delta for a requested file build. |

Start with 802 C# files: a console app, 16 libraries with 50 files each and a
shared dependency. Compare to the same sources compiled as one project. Keep
implicit restore, no-restore and explicit multithreading results separate.
Time from request to usable files, not just the compiler. Keep process launch,
initialization and warm requests distinguishable. Report regressions and
fallbacks, not just wins.

## Decision log

- [001: Retain MSBuild as the planner](decisions/001-planner.md)
- [002: Drain file notifications at the request boundary](decisions/002-journal.md)
- [003: Reuse the SDK compiler task and precompute deployment](decisions/003-hosted.md)
- [004: Model observable values and measure the developer loop](decisions/004-observability.md)
- [005: Request a common SDK output tree](decisions/005-common-output.md)
- [006: Treat source grouping as migration](decisions/006-grouping.md)
- [007: Deliver a local tool and measure the actual save loop](decisions/007-developer-loop.md)
- [008: Keep concurrent compiler replay opt-in](decisions/008-parallel.md)
- [009: Replay web compiler inputs, not the static asset pipeline](decisions/009-web.md)
- [010: Keep build semantics in the SDK and engine](decisions/010-engine.md)
- [011: Index the ordinary scheduler, not project outputs](decisions/011-scheduler.md)
- [012: Compare engine and target profiles independently](decisions/012-paired-profiles.md)
- [013: Share decisions, not mutable project state](decisions/013-shared-work.md)
- [014: Separate compiler dependencies from debug provenance](decisions/014-compiler-fanout.md)
- [015: Read completed project results instead of scheduling another request](decisions/015-project-queries.md)
- [016: Separate project discovery from target execution](decisions/016-graph-setup.md)
- [017: Resume evaluation only for projects that need execution](decisions/017-resumable-evaluation.md)
- [018: Compile the workspace, not one project at a time](decisions/018-workspace-compilation.md)
- [019: Turn tiered PGO off for CI and one-shot builds](decisions/019-tiered-pgo.md)
- [020: Run the SDK once per kind of project](decisions/020-build-shapes.md)
- [021: Reuse what the SDK said last time](decisions/021-saved-shapes.md)
- [022: Reuse saved answers in CI](decisions/022-portable-shapes.md)

See the [benchmark ledger](results/README.md) for raw data and tradeoffs.
