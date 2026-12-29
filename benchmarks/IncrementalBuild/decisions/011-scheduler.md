# 011: Index the ordinary scheduler, not project outputs

**Decision: keep the [MSBuild candidate](https://github.com/dotnet/msbuild/commit/366acf9f2d8894aff047f24c09efcf8018de06f9)
isolated for replication.** Improve the cost of finding work even when
there has never been a previous build. Do not depend on a resident
workspace, change assembly identities, or replace any task or target.

The ordinary scheduler can repeatedly search a wide queue for requests
that cannot be there. It can also revisit every configuration already
assigned to a worker each time it balances load. Index the facts that
are stable for the lifetime of the request:

- Count [queued traversals and proxies](https://github.com/dotnet/msbuild/blob/366acf9f2d8894aff047f24c09efcf8018de06f9/src/Build/BackEnd/Components/Scheduler/SchedulingData.cs#L265-L278).
  Decrement on **every** exit from the queue, including direct completion.
  Skip a priority search when the count is zero. Otherwise preserve queue
  order and check current affinity.
- Count traversal configurations once per worker on first assignment.
  [Load balancing](https://github.com/dotnet/msbuild/blob/366acf9f2d8894aff047f24c09efcf8018de06f9/src/Build/BackEnd/Components/Scheduler/SchedulingData.cs#L533-L549)
  can now subtract that count without walking all prior assignments.
- After completing a request, [check for other requests for its configuration](https://github.com/dotnet/msbuild/blob/366acf9f2d8894aff047f24c09efcf8018de06f9/src/Build/BackEnd/Components/Scheduler/Scheduler.cs#L481-L500)
  before searching for duplicate consumers. Keep the original result
  filtering, skipped-target handling and miss recovery when any remain.

**What we deliberately did not remove.** The [pending cache retry loop](https://github.com/dotnet/msbuild/blob/366acf9f2d8894aff047f24c09efcf8018de06f9/src/Build/BackEnd/Components/Scheduler/Scheduler.cs#L2007-L2014)
can still examine the whole queue. Waking consumers only on project
completion would be unsafe: `TargetBuilder` [publishes the result early](https://github.com/dotnet/msbuild/blob/366acf9f2d8894aff047f24c09efcf8018de06f9/src/Build/BackEnd/Components/RequestBuilder/TargetBuilder.cs#L140-L150)
and [adds target results as execution proceeds](https://github.com/dotnet/msbuild/blob/366acf9f2d8894aff047f24c09efcf8018de06f9/src/Build/BackEnd/Components/RequestBuilder/TargetBuilder.cs#L554).
Nor can restore and build simply share a mutated project instance:
[the engine records a missing-reference regression](https://github.com/dotnet/msbuild/blob/366acf9f2d8894aff047f24c09efcf8018de06f9/src/MSBuild/XMake.cs#L2356-L2370).

**Promotion gate.** The [paired measurements](../results/README.md#ordinary-build-scheduler)
justify a larger trial, not a default change. Reverse the cold 1,000-project
order, collect scheduler CPU and queue visits separately from latency, and
compare package-backed, multi-targeted applications with custom targets,
including failure and recovery. Before replacing cache polling with
notifications, compare proposed wakeups against actual cache hits in
the existing loop. Missed partial hits or isolation errors disqualify it.
