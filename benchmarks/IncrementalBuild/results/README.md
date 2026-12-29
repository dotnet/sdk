# Benchmark ledger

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

## Other approaches

- Initial manual compiler replay: 135 ms median with a known edit. Rejected
  as an acceptance measurement because it did not discover changes.
- On the earlier flat workload, Roslyn output caching reduced forced exact
  repeats from 519 to 356 ms; novel edits took 541 ms. Not the common case
  targeted here.
- Prior in-memory microbenchmark: 202 ms fresh emit, 164 ms after replacing
  a syntax tree, 14 ms for a known method delta applied to a live process.
  Not file builds. No live latency claim for this driver.
