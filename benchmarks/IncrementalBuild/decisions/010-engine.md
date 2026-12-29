# 010: Keep build semantics in the SDK and engine

**Reject the hand-written compiler frontend.** It guessed the generated
sources, assembly attributes, compiler options and runtime configuration,
and omitted analyzers and generators. Even a perfect result on the
generated graph would not establish compatibility. It was removed before
publication. Preview 3 remains a limited comparison point, not the design
for a general-purpose build.

**Separate static analysis from dynamic state.** A target definition can
be shared across projects, but not the items, properties, diagnostics or
outputs from the last execution. In the engine experiment, the absence of a
metadata marker rules out batching on an unevaluated expression. Where
metadata is possible, keep MSBuild's parser and per-execution lookup.
Recheck mutable outputs and invalidate parameter analysis on mutation.
Never cache a task result based on syntax. The [measurements](../results/README.md#ordinary-sdk-and-msbuild)
do not justify adopting this optimization for speed.

**Require a correctness oracle for reuse.** With a project beneath a
custom `NetCoreRoot`, a reused server skipped a real edit. The application
printed the previous answer. The [engine change](https://github.com/dotnet/msbuild/commit/a1502f3683db9d585fa432b98a3a539820aa5a08)
narrows that registration to SDK and targeting-pack directories under
the root. This is not a general solution to stale timestamps. Test both
directions: a changed program must run the new code, and an unchanged
follow-up must not invoke a compiler.

**Do not infer a plan from an ordinary no-op.** With
`ProvideCommandLineArgs=true`, a genuine skipped `CoreCompile` returned
an empty `CscCommandLineArgs`. A repeated build that happened to compile
again gave the misleading impression that capture always worked.
Keep the [existing planner](../BuildPlan.cs) on `Rebuild` until we can
validate persisted inputs or obtain actions directly from the engine.

The next performance gate is eliminating repeated graph work, not just
reducing the cost of each task. Compare ordinary builds with all project
boundaries intact. A candidate must preserve imports, task side effects,
generated sources, diagnostics and output layout before counting a win.
