# 015: Read completed project results instead of scheduling another request

**Decision: keep independently composable targets. Test a direct path
from a completed dependency to its consumers in MSBuild's graph executor.**
Do not replace all SDK tasks with one opaque task or assume every nested
MSBuild invocation represents new work.

## Why this boundary

In the archived 18-project no-op, the 69 nested MSBuild tasks broke down
into 18 [framework queries](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/Tasks/Microsoft.Common.CurrentVersion.targets#L1863-L1892),
34 [reference and manifest requests](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/Tasks/Microsoft.Common.CurrentVersion.targets#L2150-L2204)
and 17 [content queries](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/Tasks/Microsoft.Common.CurrentVersion.targets#L5297-L5309).
A task can request many projects, and its inclusive time can include waits.
The [static graph protocol](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/Tasks/Microsoft.Common.CurrentVersion.targets#L5223-L5265)
already names these dependencies. Can we use their results directly?

## Experiment

The [probe](../Offline/Queries.cs) runs the actual targets in both modes.
Each project publishes framework information, target path, native manifest,
resolved references, transitive copy items and a test view of the consumed
native references. A per-run host object shares answers only after successful
completion. The candidate still executes the SDK's filtering, framework
selection, hooks and metadata transforms. It substitutes a local task at
the nested call sites, or skips dispatch if every child answer for content
or manifests is empty. It never saves edited imports.

**An answer is not an edge.** Two consumers of the same assembly can have
different `Private` values and other metadata. The first attempt copied a
task item via its [copy constructor](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/Utilities/TaskItem.cs#L148-L165).
That introduced the DLL path as `OriginalItemSpec` before the reference
edge could supply the project path. The output comparison caught it.
Clone escaped metadata without synthesizing that field, then apply
[normal edge metadata precedence](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/Tasks/MSBuild.cs#L632-L650)
to a fresh item per consumer.

## Limits and next gate

The [timings](../results/README.md#project-queries) show cheaper requests
even with no reduction in task count on the graph with hooks. Graph setup
still dominates. Measure evaluation and graph construction separately
before investing in more task guards.

The generated fixture has one configuration per path, no restore, no
dynamic project references and no changing global properties. A path and
target alone are **not** a production key. The engine would need the exact
configuration after property removal and negotiation, target identity,
request flags, isolation checks and a completed result for this build.
Keep ordinary scheduling for misses, incomplete results, unknown edges,
failure handling and project-cache plugins. Empty-list pruning also needs
proof that no unmodeled dependency or hook can add a result.

Before recommending a product change, compare ordinary builds including
restore, compilation, diagnostic failures, multi-targeting and actual
deployment. Do not turn the lab's private XML rewrite into a shipped SDK
extension.
