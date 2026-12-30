# 013: Share decisions, not mutable project state

**Decision: keep two isolated candidates.** The scheduler can find work
sooner but doesn't remove evaluations or tasks. Instead of combining
projects or guessing compiler defaults, reuse a decision only when we
can cheaply verify everything that determined it. Keep the normal build
path for everything else.

## SDK: prove there is no reference conflict

The [census](../results/README.md#sharing-project-setup) found one repeated
list of 176 references. Other inputs differed, including project assembly
files. Don't cache whole resolution results or share `ITaskItem` objects.

The [reference plan](https://github.com/dotnet/sdk/blob/f852e42ac6d675e654a149a4fb4cf00ee0ea07f0/src/Tasks/Common/ConflictResolution/ReferenceConflictPlan.cs)
checks that every reference is non-copy-local and every source filename
is unique under the resolver's ordinal comparison, even ignoring aliases.
Aliases can remove keys but can't add collisions to that set. A non-copy-local
reference has no runtime destination. A legacy compile-time framework list
can introduce more candidates and therefore disables the shortcut.

Keep one immutable path array per retained build-scoped cache entry.
Check the current paths (including `HintPath`) and copy flags before
reuse. On uncertainty, use the original resolver. Keep current items,
analyzers, runtime inputs and manifests. The [task](https://github.com/dotnet/sdk/blob/f852e42ac6d675e654a149a4fb4cf00ee0ea07f0/src/Tasks/Common/ConflictResolution/ResolvePackageFileConflicts.cs)
also avoids indexing surviving references when there are no platform
winners to append. The measured allocation delta includes both changes.

## MSBuild: reuse the order, not the target

[Restore](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/MSBuild/XMake.cs#L2343-L2387)
sets different globals and can change imports. Reusing an executed
`ProjectInstance` could leak items and stale properties into the build.
MSBuild already caches parsed target instances. What's left is repeatedly
working out which declarations they supersede.

The [registration plan](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/Build/Evaluation/TargetRegistrationPlan.cs)
records which positions override previous declarations and which survive.
Only the ordered, case-insensitive names determine these two facts. One
plan is retained per XML cache. A different order or length replaces it;
concurrent evaluators keep their own selected plan. Alternating project
shapes can miss on every call.

The [evaluator](https://github.com/dotnet/msbuild/blob/a4a2b143970c393432d79a87ccaf2895ee56bcb4/src/Build/Evaluation/Evaluator.cs#L898-L946)
still registers each current definition, logs overrides and visits winners
in final declaration order. Hook expansion uses the current properties,
items and source locations. A replacement body or hook with the same name
can reuse the ordering decision, never yesterday's body or expanded hook.

## What would change this decision?

Run product tests first, then collect actual matches and misses in
diagnostic builds. Use the [paired comparison](012-paired-profiles.md)
with one private SDK layout, closed processes and independently selected
binaries: control, SDK only, evaluation only, both. Keep the scheduler
fixed. Include mixed imports, generated targets, package conflicts,
multi-targeting, project edits and failure recovery. Reject any output or
diagnostic mismatch. Don't promote a plan just because it saves allocations
or often matches; require repeated uninstrumented gains through verified
exit, including fresh workspaces.
