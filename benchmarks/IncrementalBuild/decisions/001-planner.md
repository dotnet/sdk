# 001: Retain MSBuild as the planner

Accepted for the experiment, 2026-12-29.

An 18-project, package-free build on SDK 11.0.101 (Linux, two CPUs) made
1,506 task calls and zero Csc calls on a no-op. Even with `-mt`, warm
`--no-restore` medians were 802 ms unchanged and 863 ms for a body edit.
Replaying a known compiler invocation and propagating the outputs took 135 ms,
but this excluded discovering the edit. These are prior observations, not
acceptance results for the driver.

Keep project evaluation, restore, framework selection, compiler options,
generated inputs and initial deployment in the SDK. Capture actions from a
real build and retain them in a session. Use reference assemblies as the
invalidation boundary. Fall back on unknown behavior rather than guessing
the semantics of arbitrary MSBuild tasks. Do not read executable plans from
an untrusted `obj` directory.

This extends the [file-app replay precedent](https://github.com/dotnet/sdk/pull/50635).
It is compatible in spirit with the [Precompute design](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/documentation/specs/proposed/precompute/precompute.md),
but [the initial CLI milestone](https://github.com/dotnet/msbuild/issues/15662)
does not provide an end-to-end executor. Use the installed SDK today rather
than block on a new engine or implement an independent project evaluator.

Alternatives: a compilation output cache helps repeated inputs but not novel
edits. An evaluation cache leaves task execution in the loop; the
[OrchardCore experiment](https://github.com/dotnet/msbuild/issues/14234#issuecomment-7011268634)
did not establish a wall-time improvement. A clean-sheet project language
would move the compatibility problem ahead of the first measurable result.

Cost: initialization is more expensive, and only a subset of projects can
use the fast path. Start with trusted, local, single-framework Debug C#
applications. Changes to the plan must invalidate it, not just the compilation.
Do not claim general build equivalence from timings on that subset.
