# 017: Resume evaluation only for projects that need execution

**Decision: keep the checkpoint internal and opt-in.** We can defer
task and target registration without repeating discovery. We do not yet
know which projects an ordinary build can safely leave unfinished.
Don't make every build pay for a checkpoint.

![Discovery stops after items and only selected projects finish evaluation.](../illustrations/resume.svg)

## What changed

[Decision 016](016-graph-setup.md) measured discovery, but threw away the
ability to execute. The [new evaluator](https://github.com/dotnet/msbuild/blob/7a10bd82795745adff54d6977ba6b94ec0ad2da2/src/Build/Evaluation/Evaluator.cs)
can now return after pass 3 with the original expander, declarations,
project data and evaluation ID. The [checkpoint owner](https://github.com/dotnet/msbuild/blob/7a10bd82795745adff54d6977ba6b94ec0ad2da2/src/Build/Instance/ProjectInstance.cs#L924-L956)
exposes the item-stage instance for read-only discovery. It publishes
`Full` only after passes 4 and 5 complete successfully. Both paths call
the same task registration, target override and hook expansion code.
Existing partial evaluations remain terminal.

Resume and disposal compete for a single continuation. Discard ends an
items-only evaluation. Failure consumes the checkpoint; recovery requires
a new evaluation. No assembly-load subscription or profiler frame runs
while parked. The active measurement excludes that pause; the interval
between evaluation start and finish events still includes it. Early pass
events describe the original full request even if the final stage is items.

## Evidence and limits

The [48 measured pairs](../results/README.md#resumable-evaluation) show
the clearest allocation reduction when we can discard most checkpoints.
With all projects resumed, we allocate slightly more. The scheduling
also changes: instead of finishing each project during graph traversal,
the candidate finishes in parallel after discovery. We cannot attribute
every timing difference to fewer passes.

The installed SDK uses an [earlier evaluator](https://github.com/dotnet/dotnet/blob/d203efbcc95e6e682202de9bfe890a1bfd20a3f9/src/msbuild/src/Build/Evaluation/Evaluator.cs).
To avoid a full restore, the [launcher](../Offline/probe.sh) applies just
the engine's evaluator patch to that source. Both timed paths compile
into the same test assembly. The [host](../Offline/Resume.cs) creates an
empty SDK-free project in a separate XML cache, clears its initial
properties and defaults, and passes that container to the real evaluator.
This is extra work on both sides, not a shipping construction path. The
initial comparison caught a doubled `MSBuildAllProjects` from the empty
container before that reset. The installed engine is the independent
oracle, not the timed baseline. The patched `ProjectInstance` wrapper
and the new engine unit tests still require a full source build.

## Where this stops

The owner must keep the collection, filesystem inputs, environment and
project data stable until it resumes or disposes every checkpoint. The
continuation retains the evaluator until then. It is not a persistent
cache, an isolation boundary for restore, or permission to run targets
on partial data. An arbitrary `UsingTask` can fail only when resumed.
Skipping it changes diagnostics if the caller promised full evaluation.
The [target protocol](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Build/Graph/ProjectInterpretation.cs#L610-L626)
can itself require full targets before execution.

Next, use actual requested targets and completed project results to
choose which projects to finish. Force full evaluation on unknown hooks
or target-map reads. Require ordinary build output and diagnostic parity,
including failure and recovery, before treating that as a build speedup.
