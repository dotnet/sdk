# 004: Model observable values and measure the developer loop

Accepted for the experiment, 2026-12-29.

Optimize time from a saved change to a correct result. A faster build that
defers work to application startup, loses diagnostics, or quietly requires
a long-lived warm server is not a free win. Keep process lifetime, output
contract, cold cost, warm distribution and correctness in every comparison.

## What to borrow

- [Bazel Skyframe](https://github.com/bazelbuild/bazel/blob/master/docs/reference/skyframe.mdx):
  register dependencies and prune when recomputing produces an unchanged
  value. In [BuildPlan](../BuildPlan.cs), one compilation has distinct
  *reference* and *runtime* results. A body edit propagates the runtime DLL
  but normally stops at the reference boundary. Unknown task reads are not
  safe cache hits. For example, the SDK can infer a resource name from a
  sibling type; [exclude that case](../EligibilityChecks.cs) rather than
  pretend a captured Csc command observes that dependency.
- [Ninja](https://github.com/ninja-build/ninja/blob/master/doc/manual.asciidoc):
  separate generating a plan from executing it. Adopt the intent of `restat`
  but compare content, not mtimes. Test timestamp-preserving edits explicitly.
- [Buck2](https://github.com/facebook/buck2/blob/main/docs/concepts/architecture.md):
  retain graph state across requests and measure materialization separately.
  A consumer needs a reference for compilation, not its own deployed copy
  of every transitive file. Test a common output tree as a different layout
  rather than silently skip writes in the existing one.
- [rustc red-green queries](https://github.com/rust-lang/rustc-dev-guide/blob/main/src/queries/incremental-compilation-in-detail.md):
  compare actual query results, not just changed inputs. Test an unused API
  and an inlined constant separately. The next finer boundary needs Roslyn
  to track binding, overload resolution, generators and diagnostics. A list
  of referenced members in yesterday's IL cannot establish equivalence.

## How to decide

Use the [C# workload](../Workload.cs) and [runner](../Benchmark.cs) for
end-to-end feedback and [report](../Comparison.cs) for distributions and
amortization. Record request-to-files and request-through-app-exit separately.
Require executable verification and forced rebuild comparison. Retain cold
and warmup samples. A primed CLI control is not a clean first build.

Borrow [Bazel's timeline approach](https://github.com/bazelbuild/bazel/blob/master/docs/advanced/performance/json-trace-profile.mdx).
Correlate a request with its phases and actual work counts. Use [separate
diagnostic passes](../README.md#explain-where-time-went) for MSBuild,
managed runtime and OS attribution. Never pool profiler timings with
latency samples. Use BenchmarkDotNet for isolated mechanisms only.

Driver-only CPU and memory miss the out-of-process compiler. For an
explicit compiler profile, start a [private server](../ProfileCompiler.cs)
with a random name and use the SDK
[task's `SharedCompilationId`](https://github.com/dotnet/roslyn/blob/main/src/Compilers/Core/MSBuildTask/ManagedCompiler.cs)
to route the edits. Never find a process by name or shut down the machine's
build servers. Validate the number of completed requests in the
[server log](https://github.com/dotnet/roslyn/blob/main/src/Compilers/Server/VBCSCompiler/BuildServerController.cs);
an idle trace after a client fell back would be misleading.

Limitations: generated graphs are controls, not a stand-in for real solutions.
Before expanding eligibility, also measure first open, restore, source and
project changes, errors and recovery on representative repositories.
