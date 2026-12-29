# Incremental build lab

An opt-in experiment for the edit/build/run loop. The unit of work is a
compiler invocation and its output copies, not a project build. No change to
`dotnet build`, project files, or default SDK behavior.

## Run it

Use a stock .NET 11 SDK on Linux and Python 3. From the SDK checkout:

```bash
lab="$PWD/benchmarks/IncrementalBuild"
cd "$(mktemp -d)" # select the installed SDK, not the checkout's global.json
dotnet build "$lab" -c Release -p:ImportDirectoryBuildProps=false \
  -p:ImportDirectoryBuildTargets=false -p:ImportDirectoryPackagesProps=false
driver="$lab/bin/Release/net11.0/IncrementalBuild.dll"
python3 "$lab/measure.py" "$driver" --check --projects 4 --files 12
python3 "$lab/measure.py" "$driver" --rounds 25 > session.csv
python3 "$lab/measure.py" "$driver" --journal --rounds 25 > journal.csv
python3 "$lab/measure.py" "$driver" --journal --hosted --rounds 25 > hosted.csv
python3 "$lab/measure.py" "$driver" --rounds 25 --baseline mt > msbuild.csv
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
The contract is runnable Debug files for a local SDK console or library
graph with ordinary project references, one directory per project, default
output layout, no packages, custom imports, resources or build extensions.
`ProjectGraph.cs` lists the supported XML subset. Unsupported project syntax
or Directory.Build customizations use normal builds. Do not change the SDK,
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

`--hosted` runs the SDK's Csc task directly in this single-threaded driver,
instead of launching a compiler client process for each affected project.
Both paths use shared compilation. `Hosted` reports which path was selected.
Use the SDK that built the driver; a different compiler path falls back to
the external client. Do not embed this host in a concurrent process.

`measure.py` generates a fresh temporary workspace. Timings include request
and reply over stdin/stdout; sample -1 includes session startup, sample 0
warms up the edit loop, positive rounds count toward nearest-rank p95.
Each request runs the resulting app outside the timer. The final files under
bin and promoted reference assemblies are compared against SDK Rebuild.
`--baseline default` and `--baseline mt` exclude restore after setup;
`--baseline restore` includes implicit restore with `-mt`. Baselines launch
the CLI per request, not an in-process engine. `--projects 1` uses one flat
project. Use `--files` to change the number of generated library files.

## Scorecard

| Gate | Acceptance criterion |
| --- | --- |
| Correctness | Run the changed app and compare deployed files with a forced SDK rebuild. No stale success after an error, preserved timestamp, or missing output. |
| Warm no-op | p95 under 100 ms, including change detection; zero project evaluations, targets and compilers. |
| Shared method body | p95 under 300 ms including deployment; one compile, unchanged consumer binaries. |
| Public contract | Never skip a necessary consumer compilation. Test an inlined constant separately from an unused public method. |
| Scale | Compare 1, 18, 200 and 1,000 projects. Record cold cost separately from warm requests and measure the cost of validation. |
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

See the [benchmark ledger](results/README.md) for raw data and tradeoffs.
