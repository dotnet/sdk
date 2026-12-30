# Test flakiness and test-debt review: June-December 2026

## Result

The strongest opportunities are to eliminate shared test-process state, synchronize
on observable readiness and shutdown, and make dependency and filesystem assumptions
explicit. More blanket retries or longer timeouts would conceal several of the
observed defects rather than fix them.

The [complete issue catalog](test-flakiness-2026-12-catalog.csv) contains **191 unique
issues**: **156 opened or closed in the six-month window**, plus **35 older, still-open
labeled issues**. Every row includes the issue title and URL, creation and closure
timestamps, current state and state reason, labels, search membership, primary
symptom bucket, closing-PR links where recorded, and a resolution caveat.

This is a research snapshot, not an implementation of the recommendations. It does
not establish a repository-wide flaky-test rate or independently verify that every
reported fix works.

## Scope, evidence, and reproducibility

- **Repository:** `dotnet/sdk`.
- **Window:** 2026-06-02 through 2026-12-02, inclusive UTC dates, observed on
  2026-12-02 at approximately 10:34 UTC. December 2 is necessarily partial.
- **Selection:** all issues currently labeled `Test Debt`, `Known Build Error`,
  `live-build-incident`, or `blocking-clean-ci` with a creation or closure date in
  the window, expanded with title searches for `flaky`, `flakiness`, `intermittent`,
  `hang`, `timeout`, and `transient`. Include both open and closed issues. Three
  further issues come from a manual review of `"flaky" in:body` hits (see below).
- **Backlog supplement:** all currently open issues carrying either label and
  created before June 2. These are separate from the six-month totals.
- **Sources:** live GitHub issue bodies, all comments, closure reasons and
  closure/reopening/cross-reference timeline items; representative merged PR
  patches; and repository source at checkout
  `5344b59e8c29f5de966691deb66f04497c889db4`.
- **Collection:** paginate searches at 100 results per page, reject
  `incomplete_results=true`, and deduplicate by issue number. No query exceeded
  GitHub's 1,000-result search ceiling. Discussion retrieval requested 100
  comments and 30 relevant timeline items per issue; observed maxima were 33 and
  18, respectively, so neither discussion collection was truncated.

The CSV's `query_membership` column preserves inclusion provenance. These are
the exact search suffixes, each prefixed with `repo:dotnet/sdk is:issue`:

| Search | Count before deduplication |
|---|---:|
| `label:"Test Debt" created:2026-06-02..2026-12-02` | 59 |
| `label:"Test Debt" closed:2026-06-02..2026-12-02` | 54 |
| `label:"Known Build Error" created:2026-06-02..2026-12-02` | 67 |
| `label:"Known Build Error" closed:2026-06-02..2026-12-02` | 76 |
| `flaky in:title created:2026-06-02..2026-12-02` | 24 |
| `flaky in:title closed:2026-06-02..2026-12-02` | 27 |
| `flakiness in:title created:2026-06-02..2026-12-02` | 6 |
| `flakiness in:title closed:2026-06-02..2026-12-02` | 5 |
| `intermittent in:title created:2026-06-02..2026-12-02` | 14 |
| `intermittent in:title closed:2026-06-02..2026-12-02` | 13 |
| `label:"live-build-incident" created:2026-06-02..2026-12-02` | 37 |
| `label:"live-build-incident" closed:2026-06-02..2026-12-02` | 25 |
| `label:"blocking-clean-ci" created:2026-06-02..2026-12-02` | 1 |
| `label:"blocking-clean-ci" closed:2026-06-02..2026-12-02` | 1 |
| `hang in:title created:2026-06-02..2026-12-02` | 18 |
| `hang in:title closed:2026-06-02..2026-12-02` | 13 |
| `timeout in:title created:2026-06-02..2026-12-02` | 14 |
| `timeout in:title closed:2026-06-02..2026-12-02` | 11 |
| `transient in:title created:2026-06-02..2026-12-02` | 2 |
| `transient in:title closed:2026-06-02..2026-12-02` | 0 |
| Manual review of `"flaky" in:body`, created or closed in the window | 3 |
| `label:"Test Debt" is:open created:<2026-06-02` | 31 |
| `label:"Known Build Error" is:open created:<2026-06-02` | 4 |

For example, reproduce a search using PowerShell and GitHub CLI:

```powershell
gh api -X GET search/issues `
  -f 'q=repo:dotnet/sdk is:issue label:"Test Debt" created:2026-06-02..2026-12-02' `
  -f per_page=100 -f page=1

gh api repos/dotnet/sdk/issues/57321
gh api repos/dotnet/sdk/issues/57321/comments --paginate
gh api repos/dotnet/sdk/issues/57321/timeline --paginate
```

The `"flaky" in:body` searches return 53 created and 39 closed hits. Most are
bot templates (`[vendored-sync]` drift reports, `[CI triage]` reports) that only
mention the word. Only [#54956](https://github.com/dotnet/sdk/issues/54956),
[#54963](https://github.com/dotnet/sdk/issues/54963), and
[#54967](https://github.com/dotnet/sdk/issues/54967) directly concern test
flakiness without matching another query, so only they were added. Title
searches for `race`, `unstable`, `sporadic`, and `randomly` were also probed;
their in-window hits were product issues and were not added.

Inspect `total_count` and retrieve further pages as necessary; do not assume the
first search page is complete. Repeat each suffix above, union the results by
issue number, and keep the older open cohort separate. Labels, states, comments,
and counters are mutable, so a later execution need not reproduce this snapshot.

### Completeness boundaries

The catalog is complete for those queries, **not all failures experienced by the
repository**. Current labels cannot recover removed labels; the title expansion
cannot discover every unlabeled report. Closed historical debt outside the window
and older unlabeled open reports are not included. Generic area labels such as
`Area-dotnet test` describe product ownership, not test flakiness, and were not
treated as inclusion criteria.

Creation/closure queries are not a complete event history: the monthly table below
uses the captured `created_at` and `closed_at`, not every close/reopen transition.
No exhaustive Azure DevOps/Helix run census, attempt/pass denominator, rerun-cost
measurement, dump investigation, or local test reproduction was performed.
Issue-reported root causes remain attributed evidence unless supported by the
inspected source or patch.

Five keyword matches concern product reliability rather than flaky tests:
[workload downloads](https://github.com/dotnet/sdk/issues/20617),
[installer removal](https://github.com/dotnet/sdk/issues/51003),
[workload repair](https://github.com/dotnet/sdk/issues/54079),
[bootstrap architecture detection](https://github.com/dotnet/sdk/issues/54683), and
[dotnetup telemetry flush timeouts](https://github.com/dotnet/sdk/issues/54753).
They remain in the catalog, explicitly marked, rather than disappearing from the
search reconciliation. Likewise, an automation feature and a monitor false
positive are not counted as evidence of test nondeterminism.

## Inventory

### Six-month cohort

Of the 156 issues, **124 were created in the window** and **32 were older issues
closed during it**. At the snapshot, **32 were open and 124 closed**.

| Current label membership, mutually exclusive | Issues |
|---|---:|
| `Test Debt` only | 46 |
| `Known Build Error` only | 55 |
| Both labels | 29 |
| `live-build-incident` only | 7 |
| Title search or manual body review only | 19 |
| **Total** | **156** |

| Month, UTC | Created in window | Captured closure date in window |
|---|---:|---:|
| June 2-30 | 31 | 29 |
| July | 25 | 25 |
| August | 16 | 15 |
| September | 16 | 26 |
| October | 5 | 9 |
| November | 31 | 17 |
| December 1-2, partial | 0 | 3 |
| **Total** | **124** | **124** |

Do not interpret the November filing increase as a measured rise in flaky
executions. Automated discovery and triage affect how many issues are filed;
for example, [the monitor tracking issue](https://github.com/dotnet/sdk/issues/55553)
records that automation was being introduced during this period.

### What "closed" actually means

| GitHub state reason | Period issues | Interpretation |
|---|---:|---|
| `COMPLETED` | 88 | Author/automation marked completed; not independent fix verification |
| `NOT_PLANNED` | 31 | Includes inactivity closure, duplicate/cascade handling, and servicing decisions |
| `DUPLICATE` | 5 | Additional reports, not five additional root causes |
| **Total closed** | **124** | **Not a count of 124 fixed flaky tests** |

Among the 31 `NOT_PLANNED` issues, **26 have explicit automatic zero-hit closure
comments**. The [stale workflow](../../.github/workflows/stale.yml) marks KBEs
stale when the parsed monthly counter is zero and closes them after a further
seven days; it does not check whether a linked test is still skipped or whether
the matcher is observing the relevant logs.

There are concrete reasons not to equate that outcome with a fix:

- [#55551's investigation handoff](https://github.com/dotnet/sdk/issues/55551#issuecomment-5839231528)
  explicitly says **not fixed**: patterns matched downloaded logs but fresh Build
  Analysis validation did not match. The issue was subsequently auto-closed.
- [#56132](https://github.com/dotnet/sdk/issues/56132) closed through a
  [quarantine PR](https://github.com/dotnet/sdk/pull/56134), not a fix to the
  underlying Razor regression. The discussion preserves
  [dotnet/roslyn#85132](https://github.com/dotnet/roslyn/issues/85132) as tracking.
- [#55408](https://github.com/dotnet/sdk/issues/55408) reopened because a preview
  branch lacked the fix, then closed following a servicing decision not to
  backport there.
- [#56176](https://github.com/dotnet/sdk/issues/56176) closed through
  [#56179](https://github.com/dotnet/sdk/pull/56179), which corrected a monitor
  that mistook timeout parameter text for hang evidence. That was a reporting
  defect, not proof of a hanging analyzer test.

### Primary symptom buckets

These are mutually exclusive **research classifications**, not confirmed root-cause
counts. A file lock can arise from a lifecycle or parallelism bug; a missing
package can be deterministic. Ambiguous reports remain in the insufficient-evidence
bucket instead of receiving an invented cause. CSV notes call out important
exceptions and duplicate relationships.

| Primary symptom / debt type | Period | Older open backlog |
|---|---:|---:|
| Lifecycle / readiness / event ordering | 43 | 4 |
| Network / dependency / toolset assumptions | 27 | 7 |
| Deterministic contract / baseline / product defect | 24 | 3 |
| Insufficient mechanism evidence | 18 | 4 |
| Filesystem / paths / timestamps | 16 | 0 |
| CI orchestration / monitoring | 11 | 0 |
| Shared state / concurrent output | 9 | 2 |
| Product reliability, not test-flake evidence | 5 | 0 |
| Coverage / disabled-test debt | 3 | 15 |
| **Total** | **156** | **35** |

## Patterns and prevention

### 1. Isolation matters more than simply turning parallelism off

[#56258's follow-up](https://github.com/dotnet/sdk/issues/56258#issuecomment-5637334393)
corrected the original machine-environment explanation: one test mutated
LLM-detection environment variables while other classes constructed MSBuild
commands in the same process. A resource lock on the writer did not protect
unlocked readers. [#56264](https://github.com/dotnet/sdk/issues/56264) similarly
captured a help snapshot while another test changed `DOTNET_NOLOGO`.

The problem is broader than environment variables:
[#44878](https://github.com/dotnet/sdk/issues/44878) involved shared Visual Studio
instance discovery; [#54960](https://github.com/dotnet/sdk/issues/54960) involved
concurrent test-output writes. The latter closed through
[#54985](https://github.com/dotnet/sdk/pull/54985); the current
[output helper](../../test/Microsoft.NET.TestFramework.MSTest/TestContextOutputHelper.cs)
locks both writes and reads.

**Already present:** [test guidance](../../test/AGENTS.md) prioritizes child-process
environment overrides, per-case directories, and compatible resource locks;
[test defaults](../../test/Directory.Build.props) serialize new MSTest projects
until audited and enable recommended analyzers. The maintainer-invoked
[parallel-safety audit](../../.github/workflows/parallel-safety-audit-command.md)
reviews a PR's changed MSTest tests, including mutations reached through helpers,
fixtures, and base classes, and its
[shared instructions](../../.github/workflows/shared/parallel-safety-audit-shared.md)
flag coverage gaps where code under test reads more state than the lock covers.
The daily [ResourceLock refactoring](../../.github/workflows/resource-lock-refactoring.md)
workflow opens one bounded draft PR at a time that removes or locks shared test state.

**Recommended extension:** audit readers as well as writers before raising
parallelism. The existing audit runs only when a maintainer requests it on a PR.
It covers that PR's changed tests, or the whole assembly when the PR enables or
widens parallelism, but nothing requires it for such a PR. Prefer injected
environment providers for in-process command tests
and `WithEnvironmentVariable` for subprocesses. Add focused enforcement for
process environment/CWD mutation, and retain documented exceptions for genuine
process-wide behavior. A custom analyzer is a possible follow-up, not a prerequisite:
first establish which patterns existing MSTest diagnostics already catch.

Do not globally serialize all projects as the permanent fix. Use bounded
parallel stress on the affected classes to demonstrate that isolation works.

### 2. Tests often observe an intermediate event, not the required state

[#53661](https://github.com/dotnet/sdk/issues/53661) recurred after the broad
parallelism mitigation in [#54943](https://github.com/dotnet/sdk/pull/54943).
The later [#55618](https://github.com/dotnet/sdk/pull/55618) explicitly waited for
dependency-resolution output instead of assuming it had arrived when application
output appeared. That handshake is visible in the current
[project-update tests](../../test/dotnet-watch.Tests/HotReload/ProjectUpdateInProcTests.cs).

Shutdown is another boundary:
[#56131](https://github.com/dotnet/sdk/issues/56131) closed through an
[Aspire WebSocket shutdown fix](https://github.com/dotnet/sdk/pull/56135), yet
the same named test appears in [#57363](https://github.com/dotnet/sdk/issues/57363).
That establishes recurrence of the symptom, **not** that the newer incident has
the same root cause or contains the same component versions.

File-watch notifications are also not an ordered transaction log.
[#55357](https://github.com/dotnet/sdk/issues/55357),
[#55518](https://github.com/dotnet/sdk/issues/55518), and
[#55588](https://github.com/dotnet/sdk/issues/55588) report ordering/kind assumptions.
The current [watcher test helper](../../test/dotnet-watch.Tests/FileWatcher/FileWatcherTests.cs)
waits for the expected set of notifications rather than asserting callback order.

**Recommended extension:** reuse explicit ready/connected/flushed/exited
completion signals; register observers before triggering work; propagate
cancellation; and await child-process and server disposal before mutating files.
For async unit tests, prefer controlled completions or fake time where the code
supports it. Keep a real end-to-end timing contract where timing is the feature.
On timeout, emit the last lifecycle stage, PID/process tree, stdout/stderr, and
whether cancellation and cleanup completed.

Do not "fix" [#57338's 137-versus-130 exit](https://github.com/dotnet/sdk/issues/57338)
by accepting either code: the signal/exit contract is what the test must prove.

### 3. Filesystem semantics repeatedly leak into assertions

The catalog includes binlog locks
([#54817](https://github.com/dotnet/sdk/issues/54817)), background file access
([#55164](https://github.com/dotnet/sdk/issues/55164)), relocation during cleanup
([#57158](https://github.com/dotnet/sdk/issues/57158)), and Windows path limits
([#56498](https://github.com/dotnet/sdk/issues/56498),
[#56499](https://github.com/dotnet/sdk/issues/56499),
[#56500](https://github.com/dotnet/sdk/issues/56500)).

[Apphost regeneration](https://github.com/dotnet/sdk/issues/57354) is a useful
next investigation: the current
[test write helper](../../test/sdk-tasks.Tests/SdkAppHostLayoutTests.cs) does not
explicitly order rewritten input timestamps after previously generated hosts.
Timestamp resolution is therefore a plausible explanation to test against the
binlog and input/output times, **not an established diagnosis from this review**.

[The NuGet HTTP-listener report](https://github.com/dotnet/sdk/issues/57339)
fails during cleanup, not the search assertion. The current
[server helper](../../test/dotnet.Tests/CommandTests/Tool/Search/NugetSearchApiRequestTests.cs)
still calls `Stop()` followed by `Close()`; changing cleanup needs a targeted
cross-platform reproduction rather than assuming a startup-port collision.

**Recommended extension:** use short, isolated per-case roots; include at least
one realistic Helix-depth FullFramework scenario; explicitly control timestamps
in incrementality tests; and ensure process/stream ownership ends before
copy/move/delete. A bounded retry for a proven transient lock can be reasonable,
but preserve the first failure and final failure, and fix leaked ownership first.

### 4. External state creates both genuine intermittency and deterministic breaks

Network-sensitive tests recur in template discovery/search and containers:
[#51147](https://github.com/dotnet/sdk/issues/51147),
[#51154](https://github.com/dotnet/sdk/issues/51154),
[#51574](https://github.com/dotnet/sdk/issues/51574), and
[#55495](https://github.com/dotnet/sdk/issues/55495).
Other failures are missing inputs rather than random network behavior:
[targeting packs](https://github.com/dotnet/sdk/issues/56057),
[OpenAPI package versions](https://github.com/dotnet/sdk/issues/57043), and
[formatter feed authorization](https://github.com/dotnet/sdk/issues/57033).
[An unversioned F# template dependency](https://github.com/dotnet/sdk/issues/57031)
changed snapshot output without a corresponding test change.

**Already present:** the `Execute(params string[])` path in
[TestCommand](../../test/Microsoft.NET.TestFramework/Commands/TestCommand.cs)
supports bounded retries for recognized transient failures. Adding a second
generic retry layer is not the first missing capability.

**Recommended extension:** move assertion-focused tests to local feeds, captured
search data, or local registries, while retaining a separately identified live
integration lane. Pin dependency versions when freshness is not under test.
Preflight required tools/packs/feed access once per work item and report setup
failure separately from test failure. Do not retry authorization errors,
unavailable package versions, or assertion mismatches as if they were transient.
Retain required repository-wide vulnerability auditing; test-output isolation is
not justification to suppress real product dependency vulnerabilities.

### 5. Monitoring and closure policy can hide recurring debt

There is already a substantial
[CI quality monitor](../../.github/ci-quality-monitor/README.md), not an absence
of automation. Current
[recurrence policy](../../.github/ci-quality-monitor/collector-policy.mjs)
compares the same named test and mechanism across different commits; current
[timeout parsing](../../.github/ci-quality-monitor/helix/parsing.mjs) distinguishes
actual evidence from timeout-like parameter text. The weekly
[stale-reference check](../../.github/stale-reference-check/README.md) finds
ignored MSTest tests, TODOs, and workarounds whose referenced issues or PRs may
be resolved, and files at most five open revalidation issues at a time.

However, [collector-side deduplication](../../.github/ci-quality-monitor/issue-deduplication.mjs)
reads failure fingerprints from up to 500 recently updated **open** issues.
The workflow also instructs the agent to search recently closed issues; these
are complementary safeguards, not a guarantee against re-filing.
Repeated report families include
[Aspire](https://github.com/dotnet/sdk/issues/55477),
[its September report](https://github.com/dotnet/sdk/issues/56131), and
[its November report](https://github.com/dotnet/sdk/issues/57363), plus multiple
template-work-item hangs. They should be correlated by mechanism, branch, and
version, not automatically collapsed by test name.

**Recommended extension:** add a resolution ledger with distinct outcomes:
fixed and verified, mitigated/quarantined, duplicate, no longer observed,
false-positive classification, and insufficient evidence. Record the owner,
canonical mechanism, affected branches, fix/backport versions, and next review
date. A test skipped against a closed issue must remain visible as coverage debt.
The stale-reference check already surfaces such skips for revalidation; the
ledger should add what it does not keep: owner, age, and re-enable decisions for
every quarantined test, including skips with no linked issue or PR, which fall
outside that check's scope.

Before zero-hit closure, distinguish **zero observed matches** from **no healthy
observation**: record last successful matching/collection activity, branches and
queues covered, whether the test still runs, and whether a representative known
failure still matches. If coverage is unknown, mark the outcome unknown rather
than claiming the failure vanished. Matcher/pipeline outages must not silently
become evidence of a fix.

### 6. Platform coverage gaps and hang diagnostics

[#54988](https://github.com/dotnet/sdk/issues/54988) reports 13 macOS x64 work
items hitting the one-hour Helix timeout. The issue states that macOS x64 does not
run in PR validation, so these hangs surface only after merge in public CI.
Other macOS hangs follow a similar path:
[a `Process.Kill(entireProcessTree: true)` cleanup hang](https://github.com/dotnet/sdk/issues/55636)
after a runtime update, the
[MTP missing-handshake hang](https://github.com/dotnet/sdk/issues/54580), and a
[template integration-test hang](https://github.com/dotnet/sdk/issues/57241).
The latest #55636 comment notes that the affected test project was excluded, so
"no hits" there reflects missing observation, not a fix (see pattern 5).

Hangs are expensive: one stuck test consumes the whole work-item budget and
hides every later result. [#54781](https://github.com/dotnet/sdk/issues/54781)
was a hang that was really a failed assertion whose message embedded roughly
230K lines of diagnostic output; it was closed by skipping the hanging variant on
a servicing branch ([#54452](https://github.com/dotnet/sdk/pull/54452)), not by a fix.

**Recommended extension:** give each platform leg that runs only after merge an
owner and a triage expectation, or run a small sample of it in PR validation.
Keep per-test hang timeouts well below the work-item timeout so a dump names the
test quickly. Bound or tail large output in assertion messages.

### 7. Parallelism changes need an explicit migration contract

The xUnit-to-MSTest migration changed the effective scope from class-level to
method-level parallelism. [#54956](https://github.com/dotnet/sdk/issues/54956)
records tests that broke under the new scope, and
[#54967](https://github.com/dotnet/sdk/issues/54967) proposed disabling in-process
parallelism; [#54943](https://github.com/dotnet/sdk/pull/54943) applied the broad
mitigation. [#54963](https://github.com/dotnet/sdk/issues/54963) adds a reporting
trap: Helix work items whose tests were all skipped exited with code 8, and the
thread notes that PRs may have merged with those red legs overlooked.
[#54965](https://github.com/dotnet/sdk/pull/54965) fixed that by passing
`--ignore-exit-code 8` to every Microsoft.Testing.Platform Helix work item
([work item creation](../../test/HelixTasks/CreateHelixTestWorkItems.cs)). Exit
code 8 is therefore ignored today: all-skipped work items pass, but so does a
work item whose filter accidentally matches nothing.

**Recommended extension:** treat parallelism scope and zero-test outcomes as
part of any test-framework migration contract. Verify parallelism with
co-scheduled stress runs before rollout, rather than after flakes show up in CI,
and distinguish "all skipped" from "nothing matched" instead of relying on the
exit code alone.

### 8. Branch closure is part of the fix

[The satellite-output encoding report](https://github.com/dotnet/sdk/issues/55408)
and [its later servicing report](https://github.com/dotnet/sdk/issues/57032)
show why a main-branch fix is insufficient.
[The latter's closure explanation](https://github.com/dotnet/sdk/issues/57032#issuecomment-7323102774)
records both producer-side UTF-8 output and consumer-side decoding, plus the
affected backports. [The F# template report](https://github.com/dotnet/sdk/issues/57031)
also required a servicing backport.

**Recommended extension:** keep one owner through package flow and affected
branch verification. Record explicit "not servicing" decisions separately from
"fixed everywhere." For upstream fixes, record the first consumed package/build
and verify the composed shipping layout rather than closing on the upstream PR
alone.

## Catching these earlier: candidate tooling

The repository already has some guardrails:
[test defaults](../../test/Directory.Build.props) set MSTest analyzers to
`Recommended`, serialize new MSTest projects, and enable crash and hang dumps.
[Helix work-item creation](../../test/HelixTasks/CreateHelixTestWorkItems.cs)
takes the hang dump at 80% of the work-item timeout. No per-test timeout is
configured.

The pinned MSTest analyzers already cover part of this space. These severities
were checked in the `mstest-recommended.globalconfig` shipped in the pinned
`MSTest.Analyzers` 5.0.0-preview.26571.1 package:

- [MSTEST0073](https://learn.microsoft.com/dotnet/core/testing/mstest-analyzers/mstest0073)
  to [MSTEST0077](https://learn.microsoft.com/dotnet/core/testing/mstest-analyzers/mstest0077)
  are warnings under `Recommended`. These are the parallel-safety rules:
  resource-lock keys, environment and console mutation without a
  `[ResourceLock]`, current-directory changes, culture changes, and shared
  filesystem paths.
- They're active in parallelized projects. `MSTestParallelizeScope` makes
  MSTest emit `[assembly: Parallelize]` into the generated AssemblyInfo, and
  the rules look for that attribute. They stay silent in projects that keep the
  serialized `None` default. One test already cites MSTEST0074 for a fix
  ([GivenThatWeWantToBuildWithGlobalJson.cs](../../test/Microsoft.NET.Build.Tests/GivenThatWeWantToBuildWithGlobalJson.cs)).
- [MSTEST0067](https://learn.microsoft.com/dotnet/core/testing/mstest-analyzers/mstest0067)
  (avoid synchronously blocking calls) is set to `none` under `Recommended`. It's
  enabled only in `All` mode. It flags `Thread.Sleep`, `Task.Wait`/`WaitAll`/
  `WaitAny` and `Task<T>.Result` in test and fixture methods. It doesn't flag
  `Task.Delay`, which it recommends as the alternative.
- In this repository these warnings are effectively build errors. The
  [root build props](../../Directory.Build.props) set `TreatWarningsAsErrors`
  to `True`, test projects inherit it, and no rule above is exempted. Turning
  on any of these rules at warning severity therefore fails the build at every
  existing hit.

The candidates below are proposals, ordered by how directly the catalog
evidence supports them. Where an MSTest rule exists, the proposal is to rely
on it and close its gaps, not to duplicate it.

| Pattern | Mechanism | Catches | Caveat |
|---|---|---|---|
| 1, 7 Shared process state | Keep MSTEST0073 to MSTEST0077 at warning or above, and don't add new suppressions without a justification. Close their gaps instead of writing a parallel analyzer. Per the rule docs, MSTEST0074 checks the test and its class-scoped fixtures. It doesn't follow mutations made inside shared test-framework helpers: the pinned analyzer reports a call only when [`GetEnclosingTestMethod`](https://github.com/microsoft/testfx/blob/b14bf5bdeb2bb2333bbb0dbb43fa4321a7226265/src/MSTest/MSTest.Analyzers/Helpers/ParallelSafetyHelper.cs#L208-L247) finds a test or fixture method around it, walking up only through lambdas and local functions. Until it does, add a narrow banned-API entry for those helpers, or route them through a `ResourceLock`-taking wrapper. | Writers at compile time, already in place for parallelized projects | Readers such as #56258 are not caught. Pair it with the stress lane below. |
| 1, 7 Shared process state | Process-level observer with test/fixture lifecycle history. Compare state at boundaries and scheduler-controlled quiescent checkpoints; report an overlapping cohort rather than blaming the test whose snapshot changed. Optionally attribute instrumented writes with an async-flow identity. | Persistent leaks and some temporary mutations, including changes in product code | Snapshots cannot identify the writer or prove absence of interference. Polling misses short-lived changes. Start in report-only mode; see the design below. |
| 1, 2, 7 Parallelism and ordering | Scheduled stress lane that runs changed or recently flaky classes N times. It uses method-level parallelism and randomized order on the failing OS/TFM. Run it before enabling parallelism in a project. | Races and order dependence before merge or rollout | Must stay bounded and opt-in; see the 50-repetition gate below. |
| 2, 6 Hangs | Per-test and fixture budgets, cooperative cancellation through helper/child-process operations, and an independent watchdog that captures evidence before terminating an unresponsive worker. Enable MSTEST0067 explicitly for test code to flag blocking `.Result`/`.Wait()`. Start it at suggestion severity, or fix the existing hits first, because a warning fails the build here. | Identifies overdue tests or phases before the work-item deadline | A timeout alone neither stops arbitrary code nor collects a dump. Non-cooperative timeouts can leave test code running; ignored cooperative cancellation can still hang. See the design below. |
| 2 Timing waits | `Thread.Sleep`: the same MSTEST0067 opt-in, also starting at suggestion severity. `await Task.Delay(...)` used as synchronization has no MSTest rule, because MSTEST0067 recommends it as the fix. Telling a polling delay apart from a sleep-then-assert isn't reliable statically, so handle it in review guidance with the existing readiness helpers rather than a new analyzer. | `Thread.Sleep` at compile time; `Task.Delay` misuse only in review | MSTEST0067 also checks only test and fixture methods, not shared helpers. |
| 3 Filesystem | Helix leg with a deep root path and Windows long paths disabled. Add a test-helper assertion that the temp root stays below a path budget. | Path-limit failures (#56498-#56500) before they hit Helix | Simulates depth only; lock and timestamp issues still need targeted tests. |
| 4 External state | Network-off run of the hermetic lane, by removing or blocking outbound access. Live tests are opted in by category. | Tests that silently depend on feeds, search or registries | Requires the hermetic/live split from pattern 4 first. |
| 6 Platform coverage | Small sampled macOS x64 leg in PR validation, or a required owner for its post-merge results. | macOS-only hangs (#54988) before merge | Capacity cost. |
| 7 Zero-test outcomes | Refine or replace the blanket `--ignore-exit-code 8` ([#54965](https://github.com/dotnet/sdk/pull/54965)) so a work item passes when its tests were all skipped but fails when its filter matched nothing, for example by checking TRX result counts. | Accidentally emptied filters, which are silently green today because exit code 8 is ignored for all MTP work items | Needs an allow list for intentionally empty work items. |
| 5 Monitoring | Monitor rule that requires observation health (the test still runs and the matcher still matches) before zero-hit auto-closure. | Closures caused by lost coverage (#55636) | Extends the existing monitor; not a new system. |

**Where the shared state comes from.** This is based on the issue evidence and
any linked fixes for the 11 shared-state issues in the catalog. Nine are closed
and two are still open. None of the closed issues shows product code changing
process-wide state:

- **A test changed process-wide state that another code path read:** #56258
  and #56264. In #56258 the reader was product code: CLI command construction
  read the environment directly. The root fix,
  [#56275](https://github.com/dotnet/sdk/pull/56275), injected an environment
  provider into the product. #56264 was fixed with a `[ResourceLock]` on the
  test that reads the variable.
- **Test-infrastructure helper that wasn't thread-safe:** #54960, fixed in
  `TestContextOutputHelper`.
- **Interleaved output from concurrent target frameworks:** #55194, addressed by
  disabling target-framework parallelism in [#55197](https://github.com/dotnet/sdk/pull/55197).
- **Concurrent SDK processes on two-core Helix agents:** #56019 and #56229,
  mitigated by serialization in [#56020](https://github.com/dotnet/sdk/pull/56020)
  and [#56230](https://github.com/dotnet/sdk/pull/56230); shared disk/install state
  was not established as the cause.
- **Cross-process concurrency in an external API:** #44878, the Visual Studio
  setup COM API, fixed with a named mutex in product code.
- **Repo-wide parallelism decisions:** #54956 and #54967.
- **Tests that set environment variables (open):** #40801. A maintainer
  [attributes the extra `PATH` entries](https://github.com/dotnet/sdk/issues/40801#issuecomment-2372275151)
  to tests that set environment variables; the entries persisted on the
  reporter's machine.
- **Machine state on disk (open, suspected):** #25175. The author suspects three
  workload manifest tests left bad state on the test machine; the log shows a
  workload manifest version mismatch in the redist layout's `sdk-manifests`.

#45148 is not in this bucket: terminal logger progress sequences reached the
command's own redirected stdout. [#55922](https://github.com/dotnet/sdk/pull/55922)
avoided it by running the built assembly with `dotnet exec`. It's counted as a
product defect.

So tests do the writing. MSTEST0074 to MSTEST0076 cover writes made directly in
test or fixture methods, which leaves two gaps. The first is writes made through
ordinary helpers: for example,
[`WithOptOut`](../../test/Microsoft.DotNet.MSBuildSdkResolver.Tests/GivenACachingWorkloadResolver.cs)
sets an environment variable in a plain helper, and its callers are locked by
hand, so the analyzer wouldn't flag a missing lock. The second is the reading
side: product code that reads ambient state directly, and mutable instance state
in shared test helpers. None of these is a direct write in a test method, so the
MSTest rules can't see them. State on disk, as suspected in
#25175, is outside both the environment rules and the process-level observer;
it needs resource-specific observation or isolation, as noted for installation
state in [shared-state observation](#shared-state-observation-with-parallel-tests).

**A new rule only where the evidence points.**

- *Product side (repo-specific, not MSTest).* Flag direct
  `Environment.GetEnvironmentVariable` calls in CLI command construction, and
  route them through `IEnvironmentProvider` as #56275 did. There are 78 direct
  reads in 49 `src/Cli` files today, so this must start with a checked-in
  baseline of existing calls. It should apply only to new code in the
  command-construction paths, and allow process entry points.
- *Test side (MSTest).* Rather than a new rule, extend MSTEST0074 in two ways:
  - Follow calls into helpers in the same compilation, one level deep.
  - Add an `.editorconfig` option listing repository-specific mutators, such as
    environment-scope helpers. They're then checked like
    `Environment.SetEnvironmentVariable`.

  A separate "static mutable field written from a parallel test" rule would not
  catch #54960, which involved concurrent access to an instance-owned `StringBuilder`;
  hold that proposal until evidence of static-field races appears.

**Keeping false positives low enough that rules aren't routinely suppressed.**

- Fire only when the effective configuration makes the race possible. The
  parallel-safety rules already require `[assembly: Parallelize]`.
- Recognize the safe patterns rather than asking people to suppress them:
  - `[ResourceLock]` or `[DoNotParallelize]`.
  - Environment set only on a child process (`ProcessStartInfo.Environment`,
    the test framework's `WithEnvironmentVariable`).
  - State owned by one test, such as a per-test temporary directory.
- Report each mutation once, at the place it happens, not at every caller. Ship
  a code fix (MSTEST0074 already adds the `[ResourceLock]`), so complying costs
  less than suppressing.
- Introduce new rules at info severity with a baseline, measure the hits on this
  repository, and promote them only after triage shows mostly true positives.
- Track the suppression count in CI and require a justification for each one.
  A growing count shows the rule is noisy.
- Don't flag arbitrary ambient reads as concurrency defects. They're common
  and mostly safe; the targeted provider rule above is an architectural policy,
  not proof of a race. Runtime observation and stress can provide evidence of
  interference, but a snapshot comparison alone cannot establish a reader race.

A practical start is to pilot MSTEST0067 at suggestion severity, or after
fixing its existing hits, together with cancellation-aware test budgets in one
affected project. Add the stress lane and the network-off run once
the isolation and hermetic-fixture work from patterns 1 and 4 makes their
results meaningful.

### Timeout detection is not safe termination

The current [test configuration](../../test/testconfig.json) sets output
capture but no per-test budget. The
[Helix dispatcher](../../test/HelixTasks/CreateHelixTestWorkItems.cs) sets the
hang-dump inactivity timeout to 80% of the work-item budget. Inactivity is
different from one test's elapsed time: other parallel tests can keep making
progress while one remains stuck.

Examples to distinguish are waiting indefinitely for a child process or a
readiness signal, deadlocking on a lock, and starving the thread pool with
synchronous waits. A slow test is not necessarily any of these. MSTEST0067
recognizes certain blocking calls; it cannot prove that a call deadlocks,
detect every blocking helper, or determine the right duration for an end-to-end
test.

The [pinned MSTest timeout implementation](https://github.com/microsoft/testfx/blob/b14bf5bdeb2bb2333bbb0dbb43fa4321a7226265/src/MSTest/MSTestAdapter.PlatformServices/Execution/TestMethodInfo.Execution.Timeout.cs)
has two materially different paths:

- Non-cooperative timeout can return a timed-out result while the worker is
  still executing. Continuing to schedule tests in that process risks further
  shared-state interference.
- Cooperative timeout signals cancellation but depends on the test and its
  callees observing it. An ignored token or a blocking native call can still
  consume the work-item budget.

There is a concrete integration point to audit:
[TestCommand.Execute](../../test/Microsoft.NET.TestFramework/Commands/TestCommand.cs)
passes `ProcessLifecycle.CancellationToken` into child execution, not a
per-test MSTest token. The underlying
[Command](../../src/Cli/Microsoft.DotNet.Cli.Utils/Command.cs) supports a
cancellation token and process termination. Merely configuring MSTest's
timeout does not wire that test deadline through this helper.

A proposed layered policy is:

1. Record each test attempt/data case and fixture phase with a monotonic start
   time. Derive initial budgets from observed durations on each OS/TFM,
   retaining headroom and explicit overrides for long scenarios.
2. At the soft deadline, record the test/phase, signal its cancellation token,
   and propagate that token through waits, I/O and launched commands. Preserve
   run-wide cancellation and allow bounded cleanup time.
3. If execution does not acknowledge cancellation within a grace period,
   have an independent watchdog capture active-test history and relevant host
   and child-process diagnostics, then terminate/recycle that worker. Do not
   try to abort an arbitrary managed thread or continue using a contaminated
   host.
4. Keep time for evidence collection and result upload before the outer
   work-item hard deadline. The existing inactivity watchdog remains a
   separate fallback; adding `[Timeout]` does not itself produce a dump.

MSTest provides global test and fixture budgets and
[cooperative cancellation](https://learn.microsoft.com/dotnet/core/testing/unit-testing-mstest-writing-tests-controlling-execution#cooperative-cancellation).
The watchdog/child-token integration above is a proposal, not implemented
or validated end-to-end here.

### Shared-state observation with parallel tests

**A per-test mismatch is not per-test blame.** If A starts, B changes the
current directory, and A finishes, A may only be the observer. Restoring A's
snapshot at this point would be worse: it can overwrite B's live state.

Separate the state categories first:

| State | Scope and observation |
|---|---|
| Current directory, process environment variables, console redirection, default thread cultures | Shared within a process. Observe at process scope; don't assign a boundary mismatch to the finishing test. |
| `CultureInfo.CurrentCulture` and `CurrentUICulture` | Async-flow-local on modern .NET. A legitimate culture-specific test should not be classified as corrupting sibling tests merely because its culture differs. |
| Files, registry, machine/user settings and installation state | Can outlive the host or be shared across processes. Need resource-specific observation or isolation; an in-process snapshot is insufficient. |

This culture distinction is also explicit in the
[pinned MSTEST0076 source](https://github.com/microsoft/testfx/blob/b14bf5bdeb2bb2333bbb0dbb43fa4321a7226265/src/MSTest/MSTest.Analyzers/CultureMutationUnderParallelizationAnalyzer.cs):
it flags `DefaultThreadCurrentCulture` and `DefaultThreadCurrentUICulture`,
not the ambient `CurrentCulture`/`CurrentUICulture` setters.

**Baseline observer, without instrumenting product code:**

- Retain start/end history for test attempts, setup/cleanup and fixtures, not
  only the currently active test names. A writer may have finished before
  another test notices the change.
- Observe at boundaries, optionally with sampling in a diagnostic lane. When
  two observations differ, report the tests/fixtures overlapping that
  observation interval as candidates, plus an explicit unknown/background
  writer possibility. Sampling and environment enumeration are not atomic
  snapshots of all process state.
- For stronger persistent-leak evidence, pause admission of new tests, drain
  the current batch, and compare with its baseline. This gives a
  scheduler-controlled quiescent checkpoint without serializing every test.
  Completed tests can still have unawaited work, so even this is not proof
  that one named member caused the change.
- Start with a cohort-level warning and an attachment, not failures on every
  candidate. Rerun the cohort in a fresh host, then narrow it by controlled
  combinations or serial execution. A passing serial rerun does not disprove
  a concurrency bug.
- Do not auto-restore global state while tests are active. A contaminated
  worker can be stopped/recycled once evidence is captured.

Boundary-only checks miss a change that is restored before the next
observation. Continuous overlap can also yield a very large candidate group.
Report those limitations rather than presenting a precise culprit.

**`AsyncLocal` helps attribution, not interception or isolation.** A runner
scope can carry an immutable test-attempt identity with a shared,
thread-safe completion flag. Normal `await` and `Task.Run` preserve it, so
an instrumented mutation can record the originating test, resource, time,
stack and whether its test has already completed. Do not use the test name
alone: data rows and retries need distinct identities.

The pinned MSTest already implements its experimental
[`TestContext.Current` with `AsyncLocal`](https://github.com/microsoft/testfx/blob/b14bf5bdeb2bb2333bbb0dbb43fa4321a7226265/src/MSTest/TestFramework/TestContext.cs).
It also uses an async-local scope plus a shared active flag for
[live-output lifetime tracking](https://github.com/microsoft/testfx/blob/b14bf5bdeb2bb2333bbb0dbb43fa4321a7226265/src/MSTest/MSTestAdapter.PlatformServices/Services/TestContextImplementation.LiveOutputScope.cs).
These are useful precedents, not a ready-made mutation observer.

Important boundaries:

- Setting our own `AsyncLocal` does not intercept
  `Environment.SetEnvironmentVariable`, current-directory setters or arbitrary
  static-field writes. Its value-change callback observes that async-local
  value, not other runtime state.
- Instrumentation requires wrappers or an opt-in diagnostic callback in the
  relevant code paths; test-only wrappers do not catch direct product/BCL or
  native writes. Runtime/profiler instrumentation is a more costly separate
  option with its own framework and NativeAOT constraints. Ordinary
  EventPipe tracing is not a universal mutation hook.
- `ExecutionContext.SuppressFlow`, unsafe work queuing, pre-existing worker
  threads and native callbacks can lose the identity. Record "unknown" rather
  than borrowing the identity of a test that happens to be active.
- Work queued by a test can retain its identity after the test completes.
  Keep the completion flag/history; label this as work originating from a
  completed scope. Inherited identity is not proof of semantic ownership,
  particularly for long-lived services.
- Install the scope around actual invocation and lifecycle execution, not
  merely in an async setup method whose context changes may not flow back
  to its caller. Include fixture scopes and cancellation/timeout paths.
- `ThreadLocal` cannot follow tests across `await`; `Activity.Current` can
  carry correlation but has the same interception and context-flow limits.
  Do not switch the real current directory on context switches to simulate
  async-local directories: other threads and native code still share it.
- Environment observations should stay in memory where possible. Attach
  changed key names and redacted metadata, not environment values or secrets.
  Dumps likewise require the repository's normal sensitive-artifact handling.

**Exploratory evidence:** a standalone probe in this session, hosted on .NET
11.0.0, used coordinated tasks rather than sleeps. The reader retained its
own async-local identity and `en-US` culture while observing the writer's
environment value and changed directory; the writer retained `fr-FR`.
After both finished, state matched the baseline, demonstrating why a
batch-end-only check misses temporary interference. An instrumented write
retained a completed test's identity, while a task started with suppressed
context flow had no identity. This verifies the runtime mechanism only,
not an MSTest integration or coverage of all supported targets.

The smallest useful prototype would combine a report-only process observer,
bounded batches and lifecycle history first, then instrument the existing
environment/directory helpers for stronger origin evidence. Acceptance cases
should include the reader/writer example, restoration before observation,
leaked state, late background work, suppressed flow, fixture mutation,
legitimate flow-local culture, cancellation and timeout. No such observer
has been installed in the repository by this investigation.

## Suggested implementation order

These are proposed follow-ups, not changes made by this document. Owners below
are suggested responsibilities, not assignments.

| Priority | Deliverable | Suggested owner | Acceptance evidence |
|---|---|---|---|
| P0 | Trustworthy resolution and observation-health ledger, extending the existing monitor/stale path | SDK test infrastructure and CI monitor maintainers | A zero-hit issue with unhealthy matching or a still-skipped test cannot be reported as fixed; representative false-positive and duplicate fixtures retain the correct outcome |
| P0 | Diagnose active lifecycle families: signals, telemetry persistence, Aspire shutdown | Owning CLI/watch/telemetry teams | Compare current failure artifacts with prior fixes and consumed versions; reproduce and exercise cancellation/shutdown without changing expected exit codes |
| P1 | Audit shared-state readers/writers in parallel projects, including assemblies whose parallelism was raised without the on-demand audit (which covers the whole assembly only when a maintainer requests it) and classes the one-PR-at-a-time ResourceLock workflow has not reached; add the smallest useful enforcement | Shared test harness and affected project owners | Focused stress with affected classes co-scheduled, no environment/CWD leakage, preserved command/snapshot assertions |
| P1 | Standard readiness/disposal diagnostics using existing watch/test helpers | Watch and shared harness owners | A delayed-ready or stuck-shutdown scenario fails within a bounded diagnostic deadline with lifecycle state and child-process evidence |
| P1 | Short-path and timestamp discipline in failing filesystem tests | Build tasks and test harness owners | Repeated incrementality/relocation checks under Windows FullFramework and representative Helix-like depth; input/output timestamps captured on failure |
| P1 | Owned triage for post-merge-only legs (macOS x64) and per-test hang timeouts below the work-item budget | SDK test infrastructure | A seeded hang produces a dump naming the test well before the work-item timeout; post-merge-only failures are triaged within an agreed window |
| P2 | Migration contract for test-framework changes: parallelism scope and zero-test exit codes | Test framework migration owners | Co-scheduled stress runs and an all-skipped work item behave as intended before a migration is rolled out |
| P2 | Hermetic assertion lane plus explicit live-network integration lane | Template, container, and formatter test owners | Local-fixture cases run without external network access; live failures distinguish transport, authentication, missing dependency, and assertion causes |
| P2 | Quarantine review and re-enable inventory, extending the stale-reference check's revalidation issues with ownership, age, and skips that have no linked issue | Each test area's owner with infrastructure reporting | Every skip resolves to a live debt record or an explicit removal decision; coverage debt is not erased by KBE auto-closure |

Start with targeted experiments, not a repository-wide framework replacement.
For a reproducible parallelism or timing fix, a reasonable **proposed** gate is
50 repetitions of the affected class combination on the failing OS/TFM,
including cancellation and cleanup where applicable. Zero failures in that
sample is useful regression evidence, not proof of a zero flake rate. Tune the
sample to cost and baseline frequency; do not make all tests run 50 times on
every PR.

Among the cataloged open KBEs, the highest monthly match counter belongs to
[#57321](https://github.com/dotnet/sdk/issues/57321): the issue body reports
**0 / 12 / 25** matches for 24 hours / seven days / one month.
Older open KBEs also still report monthly matches:
[#40074](https://github.com/dotnet/sdk/issues/40074) reports 22,
[#45314](https://github.com/dotnet/sdk/issues/45314) reports 13,
[#51574](https://github.com/dotnet/sdk/issues/51574) reports 12, and
[#40006](https://github.com/dotnet/sdk/issues/40006) reports 7.
These are **mutable bot counters**, not independently deduplicated failures or
a full cost ranking.

For #57321, the
[known-issue-history](https://github.com/dotnet/arcade-skills/tree/main/plugins/dotnet-dnceng/skills/known-issue-history)
analysis of 35 issue edits detected eight heuristic failure events in one
period, with the last detected counter-increase event at
2026-11-24T20:10:37Z. The live monthly counter is 25: edit-history event counts
and matched-build counts are different measures. Missing intermediate edits or
rolling-window transitions prevent treating the heuristic as an exact failure
timeline.

## Measure reduction, not issue churn

Establish a baseline before claiming improvements. Track these separately by
branch, OS/architecture, TFM, test, and mechanism:

| Metric | Definition / denominator |
|---|---|
| Observed same-input failure variation | Eligible exact test/configuration/commit groups containing both a pass and a failure, divided by all observed eligible groups; report sample coverage |
| First-attempt failure rate | Failed initial executions divided by all initial executions, separated into assertion, timeout/crash, setup/dependency, and infrastructure |
| Retry burden | Additional attempts and measured agent minutes caused by retries; keep first-attempt outcomes visible |
| Post-fix recurrence | Failures of the same mechanism on a branch/version containing the fix, not merely the same test name |
| Coverage debt | Number and age of quarantined tests, plus skips linked to closed/deleted trackers |
| Observation health | Successful expected collection/matching opportunities divided by expected opportunities, including artifact unavailability |
| Closure quality | Closures with an explicit outcome and supporting fix/version/reproduction or inactivity evidence, divided by all closures |

A pass after a retry is evidence worth investigating, not automatic proof that
the test is flaky or the infrastructure is at fault. Product changes, package
selection, external services, and mutable agent state can change the effective
inputs. Retain the first-attempt logs and report these limitations alongside any
future dashboard.
