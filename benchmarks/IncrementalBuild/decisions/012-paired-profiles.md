# 012: Compare engine and target profiles independently

**Decision:** investigate the two layers concurrently, but run one
workload at a time. A faster scheduler can execute exactly the same task
list. Conversely, [fewer task calls did not guarantee lower latency](../results/README.md#ordinary-sdk-and-msbuild).
Neither the client process's CPU nor the sum of target times measures
the user's wait.

Use the [paired profiler](../README.md#compare-runtime-profiles) to compare
each change against the same control. Keep first build, restored build,
no-op and edit separate. Only try both changes together after the
individual comparisons. Compare the combination with the control and
each change alone; don't add the individual percentages. Alternate order,
check application behavior and output hashes, and make promotion decisions
from repeated uninstrumented runs.

Two questions from [the existing profiles](../results/README.md#attribution-not-latency):

- **Engine:** how many pending requests does [the cache retry loop](https://github.com/dotnet/msbuild/blob/366acf9f2d8894aff047f24c09efcf8018de06f9/src/Build/BackEnd/Components/Scheduler/Scheduler.cs#L1982-L2017)
  visit per pass, and how many become hits? Count probes and distinguish
  missing configurations from incomplete target results before changing
  wakeups. A miss can become a partial hit before project completion.
- **Targets:** do repeated item transformations in
  [`GenerateNETCompatibleDefineConstants`](../../../src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.Sdk.BeforeCommon.targets)
  consistently cost time? Compare against reference resolution over
  multiple rounds before fusing passes. Require identical compiler symbols
  and ordering across framework families and multi-targeted projects.
  A long `ResolveProjectReferences` duration may simply be child work.

These are hypotheses, not new speedups. The compact per-round file is
for finding work to investigate, not a replacement for engine traces,
private compiler profiles or the end-to-end scorecard.
