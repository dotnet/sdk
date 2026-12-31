# Specification: Per-project features and usage telemetry

## Status and scope

**Proposed.** This specification follows the [project usage ADR](adr.md) and depends on the [sender draft](https://github.com/dotnet/sdk/pull/57490).
It requires a project observation producer, a pending store, a sender preparation handler, and `ProjectId` on applicable command events.
It does not change ordinary command telemetry beyond the approved dimension.
The sender specification owns launch, send locking, transport, and outbound retries.
This specification does not introduce a general SDK aggregation framework.

An **observation** is one filtered contribution from a project collection point.
A **report** is a versioned message for one project.
**Coverage** describes the observation times and target contexts in a report, not its upload time.
A **handoff** transfers responsibility for frozen data from the project store to the outbound store.

## Data contract

Validate all fields before they enter an observation. Use the unavailable state if a field has no value at the collection point.
Treat unavailable, empty, and false as distinct where a field supports those values.
Keep values paired with the target context in which the producer observed them.
For multi-targeting, the context includes the active TFM and RID, if present.

| Field | Local observation | Outbound report |
|---|---|---|
| `ProjectId` | Approved project identifier. Never store a raw project path. | The same identifier and scope as applicable command events. |
| Project extension | Validated `$(MSBuildProjectExtension)`. | Approved extensions such as `.csproj`, `.fsproj`, or `.vbproj`, or an approved `other` category. |
| Output type | `$(OutputType)` for the active context. | Approved strings such as `Exe`, `WinExe`, or `Library`. |
| Target frameworks | Declared TFMs and the observed TFM and framework moniker. | Approved forms, paired by context. Keep any platform qualifier in the TFM. |
| Runtime identifiers | Declared RIDs and the active `$(RuntimeIdentifier)`. | Bounded approved values. Distinguish declared from observed RIDs. |
| SDK version | Version from the producer envelope. | Preserve producer attribution in the envelope. Do not add a separate project dimension or substitute the sender version. |
| References | Filename and extension pairs after resolution. `@(ReferencePath)` is a candidate source. | Approved public names and extensions only. Private-name tokens need separate approval. |
| Files | Distinct local tokens grouped by item category and approved extension. | Counts by approved category and extension. Keep file lists and tokens local unless review approves a specific outbound form. |
| Capabilities | Allowlisted `@(ProjectCapability)` values. | Bounded approved names, not arbitrary custom values. |
| Publish and trimming properties | Candidates: `PublishAot`, `PublishTrimmed`, `PublishSelfContained`, `PublishReadyToRun`, `PublishSingleFile`, `IsAotCompatible`, and `IsTrimmable`. | Approved values only. Keep unset separate from `false`. |
| File-based program | Candidate: `$(FileBasedProgram)`. | Approved status when available. |
| Package references | Resolved package IDs and versions, including transitive entries. | Approved ID and version pairs with their TFM and RID context. |
| Framework references | Resolved framework IDs with separate targeting and runtime pack data, including transitive references. | Approved IDs and resolved version data. Keep declared versions distinct from resolved pack versions. |
| Observations | Count accepted contributions. | Observation count, not the number of user commands or successful builds. |
| Coverage and metadata | UTC observation times, contexts, identity scope, and schema version. | Explicit coverage and report semantics, plus a stable batch ID. |

Count one contribution per collection event. Inner builds can produce several observations for one command.
An exact count of logical builds requires a separate identity and deduplication rule.
Set union can ignore repeated input, but counter addition cannot.
If producers retry contributions, store their identities atomically with count updates.
Otherwise, do not retry an uncertain write. Document the possible best-effort capture loss.

Choose snapshot, interval aggregate, or delta semantics before release. Define how a consumer replaces or combines reports.
For example, replacing one file with another leaves one current file but adds two distinct files to an interval union.
Do not call that union a snapshot of the current project.
Do not add separate project flavor, project kind, or target-platform fields.

### Existing sources and gaps

[`ResolvePackageAssets.WritePackageDependencies`](../../../src/Tasks/Microsoft.NET.Build.Tasks/ResolvePackageAssets.cs#L1520-L1529) writes names from the resolved runtime target, not package versions.
Its [design-time output](../../../src/Tasks/Microsoft.NET.Build.Tasks/ResolvePackageAssets.cs#L1531-L1557) filters out transitive packages.
The resolved target graph in `project.assets.json` supplies package ID and version pairs.
Decide whether the collector uses the graph already loaded by the SDK or a task output that preserves the pairing.
This is a `ResolvePackageAssets` data gap, not a change to `ResolveAssemblyReference`.
Do not assume that a prototype cache format number is available for this change.

[`ResolveFrameworkReferences`](../../../src/Tasks/Microsoft.NET.Build.Tasks/ResolveFrameworkReferences.cs#L23-L64) emits separate targeting and runtime pack metadata.
It emits runtime pack metadata only when it finds a matching runtime pack.
Do not use a pack version as a framework reference version.
If a target has not resolved dependencies, report the graph as unavailable rather than empty.

The existing [`targetframeworkeval` event](../../../src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.TargetFrameworkInference.targets#L154-L173) includes a framework moniker, RID, output type, and publish properties.
The [`PublishProperties` event](../../../src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.Publish.targets#L221-L227) also includes `PublishSingleFile`.
These events alone do not link observations to the same project.

### Workload classification

Validate target workload tags with their owners before claiming parity with IDE telemetry.
Check event selection, value normalization, reference hash compatibility, and the set of fields the SDK can observe.
For `@(ReferencePath)`, use `%(Filename)` and `%(Extension)` as separate parts. Do not include the path.
Check whether those resolved references match the ones the IDE uses.
Check which evaluated item types and capability values match each tag.
Do not treat arbitrary capabilities or strings that look like extensions as approved fields.
Source-derived signals such as API controllers or minimal APIs need separate research.
Project creation, template signals, and Aspire tag parity are outside this mapping.

### Project identity and command correlation

Agree on derivation, lifetime, project moves, privacy scope, and cross-tool correlation with Visual Studio and VS Code.
A solution project GUID is a candidate, not an approved correlation key.

- In a solution build, the [MSBuild solution configuration](https://github.com/dotnet/msbuild/blob/ad06fdcb82ca37bb19c01a4a0930f65af6715cd8/src/Build/Construction/Solution/SolutionProjectGenerator.cs#L268-L277) pairs `Project` and `AbsolutePath`. Use a path only as a transient lookup input, never as telemetry data.
- For a project outside a solution build, consider bounded solution discovery. A project can appear in more than one solution with different IDs. Define how to select a solution.
- If an `.slnx` project has no explicit ID, [SolutionPersistence](https://github.com/microsoft/vs-solutionpersistence/blob/22c314a16af7ce6d2b6818929620fb23166f1756/src/Microsoft.VisualStudio.SolutionPersistence/Model/SolutionProjectModel.cs#L251-L254) derives its default from the project path in the solution. Use the solution model rather than reimplementing its rules.

If no solution matches, omit the solution GUID. Define an approved standalone identity before collecting data for those projects.
If the producer cannot establish an approved `ProjectId`, do not create an observation under a placeholder identity.
Treat explicit and derived GUIDs as potentially identifying. Do not assume they match the values that the IDE sends.

Start with `dotnet run`, package and reference add and remove commands, and `dotnet watch` where an applicable event exists.
Inventory the event paths before choosing the initial coverage.
For commands that act on multiple projects, define which project each event describes.
Do not evaluate additional projects or restore dependencies solely to get an identifier.
Keep ordinary event frequency and delivery behavior unchanged.

### Report envelope

Put each report in a dedicated activity with approved dimensions.
Do not make an ordinary command the parent of a report that spans observations.
[`TelemetryClient.MakeTags`](../../../src/Cli/dotnet/Telemetry/TelemetryClient.cs#L394-L411) adds common and context properties.
Do not reuse that enrichment unchanged.
Do not use the sender's working-directory hash, session ID, SDK version, or CI classification as producer facts.
Until the envelope supports multiple producer versions, do not combine observations with different producer versions in one report.
Apply the cadence to the project, even when a preparation selects multiple version-specific reports.

## Privacy and consent

Hashing makes a value pseudonymous, not anonymous.
Dictionary matching can recover predictable inputs.
A combination of approved fields can still identify an uncommon project.

- Apply consent, classification, length limits, and cardinality limits before emitting an MSBuild telemetry event or writing project telemetry to disk. An export filter does not protect a binlog.
- Never record source contents, raw paths, command arguments, environment dumps, or credentials as project telemetry. Read only the inputs needed to derive approved fields.
- Allowlist names and classify unknown values before logging or persistence. A valid grammar does not make an arbitrary custom extension, TFM, RID, capability, or dependency name public.
- Do not infer that a package or assembly is public from `NuGetPackageId`. Private feeds can serve identifying names. Review IDs and versions together with their target contexts.
- Limit access to the user's profile. Apply the same protection and retention rules to journals, temporary files, backups, and quarantine data. Logical deletion is not secure erasure.
- Version normalization rules. Case folding can merge different files on a case-sensitive filesystem. Use local tokens with a reviewed collision bound. A per-profile secret with separate hash purposes is a candidate, not an approved design.

Use the [current consent mechanism](../../project-docs/telemetry.md).
Check effective consent before collection, persistence, preparation, and upload.
Resolve consent for each build request in a persistent server, not from stale logger state.
An opted-out invocation must not prepare or send project records, including records from earlier invocations.
Process-local opt-out does not notify another running process.
Before release, define when to purge pending, frozen, and queued project records and whether re-enablement can use old data.
Do not enable the producer until this lifecycle is defined and the sender can enforce it for project records.

## Collection and preparation

Collect in eligible MSBuild requests once the required inputs are available.
Associate observations with the build request, not the lifetime of the MSBuild server.
The [existing MSBuild logger](../../../src/Cli/dotnet/Commands/MSBuild/MSBuildLogger.cs#L163-L232) shows where the CLI observes request boundaries.
It does not implement this project store.
Define which build requests and target contexts can contribute. Do not collect twice when more than one logger observes the same event.
Keep project-store locks short. Do not hold them during network I/O.
Store or collector failures must not change build outcomes.
Use the normal sender trigger. Do not launch a separate project exporter.

### Cadence

The sender checks due projects during preparation passes.
Start with an interval of approximately two hours since the last durable preparation for a project.
Store due state per project across process restarts and SDK versions.
Do not create a report for a project with no pending observations.
Do not wait for UTC midnight or start a periodic process.
Do not delay ordinary command events or retries on account of project cadence.

For example, a project first reports at 09:00 UTC. A build at 10:00 adds pending data.
A sender pass at 11:05 can prepare another report without waiting for the end of the day.
If there is no sender pass at 11:05, the next eligible pass can prepare the report.

Define first-report timing and clock rollback behavior before release.
Jobs shorter than the interval need an explicit first-report and teardown policy.
The sender draft permits a final CI step to wait for the sender. That step does not make an otherwise ineligible project due.
Do not promise an upload at teardown or change the sender's backoff rules.
Each report states the actual observation coverage, including partial days.

### Durable handoff

The handler runs only when the sender owns the send lock and runs preparation.
Bound handler work so it does not prevent the sender from processing other records.
Use the same lock order in preparation and recovery. Producers take only the project-store lock.

1. Recheck effective consent and recover incomplete handoffs.
2. Discard project data outside approved retention or quota rules. Do not upload discarded data.
3. Select a due project with pending observations.
4. Under the project-store lock, freeze the selected observations in one preparation. Persist each immutable report with a stable batch ID and exact coverage.
5. Release the project-store lock. Enqueue each report by batch ID and confirm durable outbound ownership.
6. Under the project-store lock, clear only observations with a confirmed handoff.
7. Record the project's preparation time when the preparation completes. Leave later observations pending.
8. Let the normal sender upload and acknowledge the record under the sender contract.

The project store must keep the frozen report recoverable until it confirms outbound ownership.
If the stores cannot commit together, persist a recoverable handoff record and make enqueue idempotent by batch ID.
After termination, retry the same enqueue or complete cleanup. Do not freeze the same observations under a new ID.
Recovery must distinguish a batch that never entered the queue from one that entered and no longer appears there.
Use a durable receipt that remains available until cleanup, or another protocol with the same guarantee.
If cleanup fails, do not allow upload or eviction to erase the only evidence of the handoff.
Other queued records must remain eligible to send.

Do not start a new preparation while an earlier one for that project remains incomplete.
Persist the outcome of each report in a preparation that contains more than one report.
Use a transaction or recoverable update to couple coverage cleanup and cadence state.
Retain later observations even if they have timestamps inside the earlier report's coverage.
An event emit or flush does not confirm durable queue ownership.
The handoff does not guarantee exactly-once service delivery. Use the stable batch ID to distinguish retries from new reports.

An earlier prototype took a record from the store before emitting its event. It restored the record only on a reported failure.
A process can terminate between those operations. This design retains the only durable copy until handoff.

## Project store

The project store holds mutable observations and handoff state. The outbound store holds immutable reports.
Do not choose a backend for one store based only on performance in the other.

| Option | Main tradeoff |
|---|---|
| Versioned JSON or binary records | Simple deployment. Large sets need complete rewrites unless the format supports incremental updates. |
| Content-addressed segments with a counter log | Reuses unchanged data but needs replay, compaction, and crash recovery. |
| Native SQLite | Supports transactional updates and indexes. Requires native assets, supported RIDs, and source-build review. |
| Managed relational storage | Avoids native assets. Requires evidence for integrity, concurrent writers, migration, and Native AOT support. |

For relational storage, use incremental updates instead of replacing all rows for a project.
Measure producer latency, allocations, cold reads, cleanup, and disk growth.
Test separate processes and forced termination, not just concurrent threads.
Define schema coexistence and backend migration so older SDKs do not misread newer data or publish the same report twice.
No prototype store or benchmark establishes production readiness.

## Decisions required before release

| Area | Decision |
|---|---|
| Identity and workload tags | Agree on project identity with IDE teams. Validate workload coverage and matching. |
| Data minimization | Approve field classifications, local token width, file-list handling, and any private-name representation. |
| Report semantics | Define coverage, snapshots or deltas, and consumer counting rules. Decide how to combine observations from different SDK versions. |
| Timing | Define first report, clock recovery, and short CI jobs. |
| Data lifetime | Set retention and quotas for pending, frozen, queued, and recovery state. Define opt-out deletion and re-enablement. |
| Storage | Select a backend after correctness, performance, RID, Native AOT, and source-build review. |

## Acceptance criteria

- Verify that the collector applies approved field and consent rules before data reaches any event, binlog, or store.
- Verify that opted-out invocations do not collect, persist, prepare, or upload project data. Verify the approved deletion and re-enablement policy.
- Verify that dependency IDs, versions, and target contexts remain paired. Verify that missing data does not become an empty graph.
- Verify that `ProjectId` agrees across reports and supported command events. Verify that the report retains the producing SDK version.
- Verify that one project can report more than once in a UTC day. Verify that another project's cadence does not affect it.
- Verify that ordinary command events and retries do not wait for a project's next report.
- Terminate processes before and after freeze, enqueue, and cleanup. Verify that recovery does not lose the only copy or create a new logical batch.
- Verify that late observations survive cleanup and that repeated capture follows the chosen counting rules.
- Exercise simultaneous writers, clock changes, unsupported schemas, quota limits, corrupt state, full disks, and read-only profiles without changing build outcomes.
- Validate the supported platforms and measure collection and store costs before enabling delivery.
