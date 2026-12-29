# 008: Keep concurrent compiler replay opt-in

Reject as a default on the [measured two-CPU host](../results/README.md#concurrent-replay).
The goal was at least 20% lower median through application exit with no p95
regression. Both public edits improved about 16% at the median and got slower
at p95. Neither skipped a single compilation.

Retain `--parallel` to measure on machines with different CPU and memory
budgets. The [scheduler](../BuildPlan.cs) assigns each consumer a depth
strictly after every dependency. It checks changed references before
dispatching each depth. [Two hosted tasks](../CompilerPool.cs) may compile
independent projects at once, with per-task working directories. The driver
promotes references and deploys only after that batch succeeds. Earlier
batches are not rolled back; any failure invalidates the entire plan. The
next request is an SDK Rebuild.

The next question is not how to schedule more workers. It is whether
Roslyn can prove that some binding and emission work is unnecessary.
Test this first in shadow mode: run the full oracle even when a dependency
query predicts no impact. Exercise overload additions, extension methods,
constants, changes to generated code and diagnostics. A previous method's
IL cannot prove a new lookup would choose the same symbol. Don't promise
identical downstream binaries from a runnable-only optimization.
