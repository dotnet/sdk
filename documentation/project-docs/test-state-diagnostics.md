# Test state and deadline diagnostics (prototype)

SDK test projects can run tests in parallel. A test that changes process-wide state (the
current directory, environment variables, default cultures, or the console) can then break
a different test, and a hung test can use up a whole Helix work item without naming itself.
This prototype reports both problems. It does not fail tests, restore shared state, or
cancel a test at its report-only deadline. When a test's cancellation token is cancelled
by the runner, diagnostics-enabled `TestCommand` terminates the child processes it starts
for that test.

## Enabling it

The diagnostics are off by default. Set these environment variables for the test process
(the `run-tests` runner passes them through):

| Variable | Meaning |
| --- | --- |
| `DOTNET_SDK_TEST_STATE_DIAGNOSTICS` | `1` or `true` turns the diagnostics on. |
| `DOTNET_SDK_TEST_STATE_DIAGNOSTICS_DIR` | Output directory. Relative paths are resolved once when diagnostics initialize. The default is `HELIX_WORKITEM_UPLOAD_ROOT` when set, otherwise `TestResults` beside the test assembly. If setup fails, diagnostics report the error to stderr and tests continue without diagnostics. |
| `DOTNET_SDK_TEST_STATE_DIAGNOSTICS_CHECKPOINT_EVERY` | Runs a quiescent checkpoint after every N test starts. The default, 0, turns checkpoints off. |
| `DOTNET_SDK_TEST_DEADLINE_SECONDS` | Report-only soft deadline for each test. The default, 0, turns it off. |
| `DOTNET_SDK_TEST_DEADLINE_GRACE_SECONDS` | How long a cancelled test can keep running before it is reported as unresponsive. The default is 30. |

Each test process writes `state-diagnostics-<assembly>-<pid>.jsonl`, one event per line.
Child test processes inherit these variables, so nested test runs write their own files.
For a Helix run, set `DOTNET_SDK_TEST_STATE_DIAGNOSTICS=1` in the work item's
environment before launching the test application. Leave the output directory unset
to write to the Helix upload directory.

## How it works

- `test/Directory.Build.targets` compiles
  [`TestStateDiagnosticsHooks.cs`](../../test/Microsoft.NET.TestFramework.MSTest/Diagnostics/TestStateDiagnosticsHooks.cs)
  into each MSTest test application that references `Microsoft.NET.TestFramework.MSTest`.
  To opt a project out, set `SdkTestStateDiagnosticsHooks=false`. Native AOT projects are
  excluded.
- The hooks are synchronous `[GlobalTestInitialize]`/`[GlobalTestCleanup]` methods. They
  call the [engine](../../test/Microsoft.NET.TestFramework/Diagnostics/TestStateDiagnostics.cs),
  which:
  - records each test attempt;
  - stores the attempt's identity in an `AsyncLocal`;
  - snapshots the ambient state at every test start and end.
- If the state differs between two boundaries, the engine emits a `StateChanged` event. The
  event lists the whole cohort of tests that overlapped that interval, never only the test
  whose boundary noticed the change. `unknownWriterPossible` is always true, because
  uninstrumented code, background work, and the runner itself can also write.
- Writes made through
  [`TestAmbientState`](../../test/Microsoft.NET.TestFramework/Diagnostics/TestAmbientState.cs)
  are attributed to the attempt in the current flow:
  - A change that is undone before the next boundary is reported as `TransientWrite`,
    together with the tests it was exposed to.
  - A write from work that outlived its test is reported as `LateWrite`.
  - A write made while the flow is suppressed has no owner, and is flagged.
- Quiescent checkpoints wait, up to 30 seconds, for running tests to finish. They then
  compare the state with the last clean baseline:
  - A difference is reported as `PersistentLeak` against the batch of tests since that
    baseline; no difference gives `CheckpointClean`.
  - If tests don't finish in time, the checkpoint reports `CheckpointNotQuiescent` and keeps
    the batch. Further checkpoints are deferred until all running tests finish, so queued
    starts do not each incur another timeout.
- A watchdog thread emits `DeadlineExceeded` for each test that runs past the deadline.
  It emits `UnresponsiveAfterCancellation` for each test still running after the grace
  period following cancellation of its token.
- When the diagnostics are on, `TestCommand` links the current test's cancellation token
  to the child processes it starts.
- Environment variable values are never written to the log; only names are reported.

### AsyncLocal limits

`AsyncLocal` carries identity; it does not intercept writes. Identity is lost:
- under `ExecutionContext.SuppressFlow`;
- with `UnsafeQueueUserWorkItem`;
- on native callbacks;
- on long-lived worker threads that started before the test.

In those cases a write has no owner, so the report falls back to the overlapping cohort.
`CultureInfo.DefaultThreadCurrentCulture` is process-wide, while `CurrentCulture` flows
with the execution context. Only the default cultures are compared.

## Ownership

| Concern | Owner |
| --- | --- |
| Attempt registry, boundary snapshots, cohort reports, instrumented helpers, JSONL output | SDK test harness (`Microsoft.NET.TestFramework`) |
| Report-only deadline and unresponsive-worker watchdog | SDK harness for the prototype; it can report deadlines without enabling an MSTest timeout |
| Linking the test cancellation token to child processes | SDK harness (`TestCommand`) |
| Quiescent checkpoints | SDK harness for the prototype's periodic checkpoint; MSTest provides scheduler-managed `[QuiescentPoint]` callbacks |
| Cooperative timeout cancellation and grace period | MSTest; the SDK watchdog does not enforce a timeout |
| Distinct attempt identifiers for retries and data rows and fixture scopes | MSTest |
| Worker recycling and per-test hang dumps | Runner or out-of-process infrastructure; not implemented by this prototype |
| Analyzer rule against blocking waits (`MSTEST0067`) | SDK configuration, opted in one project at a time |

[microsoft/testfx#12774](https://github.com/microsoft/testfx/pull/12774) completed
[microsoft/testfx#12712](https://github.com/microsoft/testfx/issues/12712) by adding
cooperative timeout grace, `[QuiescentPoint]`, `TestContext.TestAttemptId`, and fixture-scope
hooks. Those APIs are available on SDK `main` with MSTest `5.0.0-preview.26620.4`.
This prototype does not consume them.

## Known costs

- A checkpoint blocks the next test start until the process is quiet, or until it times
  out. After a timeout, further checkpoint waits are deferred until all running tests finish.
  Use large `CHECKPOINT_EVERY` values, or turn checkpoints off when you only need cohort
  reports. This wait runs inside global test initialization and may consume part of
  an MSTest `[Timeout]` budget.
- After a non-cooperative MSTest `[Timeout]`, cleanup can run without the initialization
  execution context, even if the test body is still running. In that case the prototype
  cannot retire the attempt reliably: later cohorts, checkpoint waits, and watchdog or
  late-write reports may be inaccurate.
- The console is compared by writer identity: the type plus the object hash. Restoring the
  original writer is therefore not reported. Replacing it with an equivalent new instance
  is reported.
