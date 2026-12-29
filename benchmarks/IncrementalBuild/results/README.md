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
| [Full scan](scan200.csv) | 200 | 20 | 84 / 130 | 281 / 367 | 1,597 |

The first driver (`ccf5594`) met the 18-project gates but missed both at
200. The next experiment replaced whole-tree validation with a synchronous
change queue. Every 18-project warm body edit still runs Csc once and
replaces 36 DLL/PDB files. No-op requires no SDK or compiler process.
The journal session's first request took 2,248 ms, including SDK Rebuild.
Do not compare its warm request latency with a cold CLI launch as if both
had the same lifecycle. CLI row -1 is already primed by `dotnet build`.

Run [measure.py](../measure.py) as described in the [lab instructions](../README.md).
The raw CSVs include launch/priming samples, driver-reported time, and
compiler and deployment counts when available. All sessions ran the app
after every request; final files were compared with forced SDK rebuilds.
Wall time excludes app launch and the comparison. The 1- and 18-project
layouts use the same 802 sources by count, with the entry point referencing
one generated class per library. Scaling changes the fan-out and entry point.

## Other approaches

- Initial manual compiler replay: 135 ms median with a known edit. Rejected
  as an acceptance measurement because it did not discover changes.
- On the earlier flat workload, Roslyn output caching reduced forced exact
  repeats from 519 to 356 ms; novel edits took 541 ms. Not the common case
  targeted here.
- Prior in-memory microbenchmark: 202 ms fresh emit, 164 ms after replacing
  a syntax tree, 14 ms for a known method delta applied to a live process.
  Not file builds. No live latency claim for this driver.
