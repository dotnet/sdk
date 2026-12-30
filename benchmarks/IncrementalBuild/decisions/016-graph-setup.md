# 016: Separate project discovery from target execution

**Decision: investigate resumable evaluation.** Don't spend the next
iteration optimizing topological sorting. Don't add a second discovery
pass to every build either. Measure whether the engine can keep the
work through item evaluation and finish registering tasks and targets
only when needed.

## Evidence

After [replacing recursive requests](015-project-queries.md), graph setup
dominated our metadata experiment. MSBuild's [graph constructor](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Build/Graph/ProjectGraph.cs#L442-L481)
already shares an evaluation context across projects. The [factory](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Build/Graph/ProjectGraph.cs#L969-L996)
normally performs full evaluation. The [graph builder](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Build/Graph/GraphBuilder.cs#L96-L126)
also discovers dependencies, adds edges and detects cycles. Measuring
the union of evaluation intervals avoids adding parallel waits together.
The [results](../results/README.md#graph-setup) show very little wall time
outside those intervals.

Stopping [after items](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Build/Evaluation/Evaluator.cs#L853-L885)
was sufficient to discover this graph, including conditional imports.
It is **not** sufficient to schedule arbitrary targets: the engine can
[consult the target map](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Build/Graph/ProjectInterpretation.cs#L610-L626).
The current cutoff finishes evaluation and returns. It does not expose
a continuation. The experiment measures the opportunity, not a compiler
or executor built around an incomplete project.

## Reuse and invalidation

The [probe](../Offline/GraphSetup.cs) also measures the cost of rebuilding
the graph around prior full evaluations. It keys by project path and
ordered global properties, then fingerprints file names and contents in
the project directory and shared root. This works only for the [closed
fixture](../Offline/QueryGraph.cs): all edits are direct children of
those directories. SDK, environment and all other files are fixed. The
table has one entry per observed configuration and is discarded on exit.
The instances are used only for discovery. No target mutates them.

A product design must account for external and generated imports, glob
membership, absent paths, environment reads, property functions, SDK
resolution and file changes during validation. On unknown inputs,
reevaluate. Measure retained memory and time through a verified app run
including the first evaluation and invalidation costs before promotion.

## Why not simply clone each project?

On SDK 11.0.101, `ProjectInstance.DeepCopy` could change the `FullPath`
of a relative project reference. With the original project in a different
directory from the process, both mutable and immutable clones resolved
against the process directory. Reading `FullPath` before copying masked
the problem: the [copy constructor](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Build/Instance/ProjectItemInstance.cs#L891-L899)
copied cached modifiers but not the project directory. The graph
[uses that metadata](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Build/Graph/ProjectInterpretation.cs#L120)
to locate dependencies.

Restoring only the missing field on disposable in-memory clones corrected
both failures. A separate [engine candidate and regression cases](https://github.com/dotnet/msbuild/commit/52aac6e84f8af275cfbb06afa42f4ca29c9cbb21)
preserve the directory. The patched engine hasn't been built or tested;
neither timing cohort uses it or relies on priming the metadata cache.
