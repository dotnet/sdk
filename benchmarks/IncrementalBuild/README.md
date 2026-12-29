# Incremental build lab

An opt-in experiment for the edit/build/run loop. The unit of work is a
compiler invocation and its output copies, not a project build. No change to
`dotnet build`, project files, or default SDK behavior.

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
