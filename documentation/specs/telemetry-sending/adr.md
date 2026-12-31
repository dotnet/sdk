# ADR: Out-of-process telemetry sending

## Status

**Proposed.**

The [implementation specification](spec.md) defines the required behavior and acceptance criteria.

## Goals

This decision has two goals. All other drivers are secondary to these goals.

1. **Remove telemetry from the main user experience.** A command must not wait for telemetry delivery, and must not do telemetry network work while it runs. This applies to local and CI use.
2. **Centralize the cost and complexity of sending telemetry.** Network delivery, retry, backoff, and storage maintenance must have one owner in one process. User-facing entry points must not contain mode-specific delivery rules.

## Context

The CLI is short-lived.
Network delivery cannot reliably finish before an interactive command exits without delaying the command.
The current design tries to deliver telemetry from inside each command process.
This puts the cost of delivery on the user, and spreads delivery rules across many components.

### Current behavior

The SDK uses the upstream `Azure.Monitor.OpenTelemetry.Exporter` with its lifecycle persistence features (#56274).
#56274 removed the SDK-owned persist-then-drain exporter that #55211 added, to avoid a long-term fork of upstream code.
The CLI configures the exporter through `AppContext` switches in [`TelemetryClient`](../../../src/Cli/dotnet/Telemetry/TelemetryClient.cs).

| Area | Current behavior |
|---|---|
| Local storage | Traces persist to `TelemetryStorageService` under the user profile, or to `DOTNET_CLI_TELEMETRY_STORAGE_PATH`. The managed and Native AOT CLIs share the `dotnet-cli` subdirectory (#56409). |
| Local, in-command drain | The exporter starts a drain 50 milliseconds after it is created, then every 120 seconds. Each request has a 30-second budget. The drain runs while the user's command runs. |
| Local, successful exit | Trace `Shutdown` waits up to 100 milliseconds for persistence. The drain budget is 0, so the exit abandons any active upload. |
| Local, failed exit | Trace `Shutdown` waits up to 300 milliseconds, and the drain budget is 300 milliseconds. Failure telemetry tries to upload before exit. |
| CI | Persistence on shutdown is disabled. Trace `Shutdown` waits for in-flight `POST` requests for up to 5 seconds. Metrics use the remainder of the same budget. |
| OTLP | When the user configures OTLP, the CI exit path applies, with the same 5-second budget. Metrics export only through OTLP. |
| MSBuild logger | When the logger owns the telemetry client, each build calls `ForceFlush` in [`MSBuildLogger.Shutdown`](../../../src/Cli/dotnet/Commands/MSBuild/MSBuildLogger.cs). The budget is 5 seconds in CI or with OTLP, otherwise 100 milliseconds. A process-exit handler adds a `Shutdown`. |
| Network timeout | `Retry.NetworkTimeout` is the shutdown timeout, 5 seconds by default. `DOTNET_CLI_TELEMETRY_SHUTDOWN_TIMEOUT_MS` changes both values. |

The managed CLI ([`Program.cs`](../../../src/Cli/dotnet/Program.cs)), the Native AOT CLI ([`NativeEntryPoint.cs`](../../../src/Cli/dotnet-aot/NativeEntryPoint.cs)), and the MSBuild logger each start this shutdown sequence.

### Cost: user experience

Delivery work in the command process has made commands slower several times.

- #56815 reported that telemetry added about 4 seconds to a no-op `dotnet build` on .NET 11 RC3. The build took 4.2 seconds with telemetry and 0.14 seconds with opt-out.
- #56863 found that exit waited on pending `POST` requests, which often take 3 to 5 seconds. The fix reduced `dotnet --version` from 2.11 to 0.21 seconds on the Native AOT path.
- After that fix, #56863 measured 0.91 seconds of telemetry overhead on a no-op build, compared with opt-out. That PR does not identify the causes of the remaining overhead.
- The fix shipped in the GA build through an internal change. A telemetry delivery regression reached release candidates before the fix.

The current design still has these user-visible costs:

- Each CI command waits up to 5 seconds for upload at exit. A pipeline runs `restore`, `build`, `test`, `pack`, and `publish` as separate commands, so the wait occurs for each command.
- Each CI build can also wait up to 5 seconds in the MSBuild logger `ForceFlush`.
- A failed local command waits up to 300 milliseconds for upload. A failed command is the result that the user wants to see fastest.
- Each local command starts an upload 50 milliseconds after start. The upload uses CPU, DNS, and TLS work in parallel with the user's command.
- A slow or unavailable endpoint makes the CI exit wait use the full budget each time.

Earlier changes treated these symptoms one at a time:

- A fixed 200-millisecond flush timeout.
- A connection-string change that removed more than 200 milliseconds from each `POST` (#55127).
- The SDK-owned persist-then-drain exporter (#55211), later replaced by upstream lifecycle persistence (#56274).
- The exit-delay fix (#56863), which changed the local persistence wait from 10 to 100 milliseconds.

Each change made one path faster and added another rule.
None of these changes removes network work from the command process.

### Cost: delivery does not make reliable progress

The local path is fast only because the exit abandons network work.

- An upload that is active at exit stops, and its blobs stay leased for 180 seconds. No other process can send those blobs until the lease expires.
- Short commands such as `dotnet --info` can exit before the 50-millisecond drain starts.
- #56274 notes that local data from a session is sent only when the user runs the SDK again before the blob lifetime of 2 days expires.
- Commands repeat partial work. A backlog can start uploading, stop at exit, and start again in the next command.

### Cost: telemetry code complexity

Delivery rules are spread across several components and modes.

- Three exit modes exist: CI or OTLP, local failure, and local success. Each mode has its own trace and metrics budgets.
- Five `AppContext` switches configure upstream exporter lifecycle behavior. One switch is changed and restored around a failure-path `Shutdown`.
- Three entry points start the shutdown sequence. The MSBuild logger also registers a process-exit handler.
- A persistent MSBuild server must flush each build without a shutdown of providers that later builds need.
- The shutdown timeout also sets the HTTP network timeout. A shorter user-visible wait therefore also drops slow uploads.
- The budgets came from measurement on a small number of developer machines. #56274 states that 300 milliseconds was enough for Native AOT failures but managed failures needed 600 milliseconds.
- Both CLIs drain the same storage directory concurrently. Lease assertions in cross-entry-point tests were unreliable and needed fixes (#57018, #57105).

The history shows the maintenance cost.
The first OTel change was reverted and re-applied (#53181, #53800).
Later changes fixed MSBuild server telemetry (#55582), MSBuild spans (#55752), and exit delays (#56863).
Each delivery mode needs timing-dependent tests for local, CI, OTLP, managed, Native AOT, and server use.

### Prior art

Azure CLI starts a separate uploader process after a command.
Its default path deletes local data before upload, so a failed upload loses that data.
Aspire CLI uses the upstream Azure Monitor exporter with durable storage and leases, but ordinary commands can still upload in-process.
This decision keeps the separate process and the durable storage, and removes in-process upload.

## Decision drivers

- Goal 1: remove telemetry network work and network waits from user-facing command execution, in local and CI use.
- Goal 2: one owner for delivery, retry, backoff, and storage maintenance.
- Make command exit time independent of endpoint latency and availability.
- Remove delivery modes. Do not add a new mode next to the old modes.
- Preserve command results when telemetry fails.
- Preserve per-command event meaning, timestamps, sessions, and trace relationships.
- Honor telemetry opt-out before persistence, launch, and upload.
- Support concurrent commands and multiple installed SDK versions.
- Keep the producer store write short. Let the drainer take as long as it needs.
- Bound memory use, request duration, disk use, and retry behavior.
- Support the managed CLI, the Native AOT CLI, and MSBuild logger entry points.
- Delivery is best effort, with possible loss and duplication.

## Decision

Separate telemetry capture from Azure Monitor delivery.

1. Ordinary CLI commands write telemetry records to an SDK-owned central store. They do not load or configure the Azure Monitor exporter, and they do no Azure Monitor network work.
2. Each ordinary telemetry-enabled command starts the hidden `dotnet send-telemetry` command (the drainer) as a detached process.
3. The drainer tries to get the drainer lock without waiting. The lock identity includes the options that select the storage, so drainers for different stores can run at the same time. If another drainer has the lock for the same store, the new drainer exits.
4. The lock owner leases each record file in the central store with an exclusive file lock, converts the records to `Activity` objects, and gives them to the upstream Azure Monitor exporter. After the exporter processes the activities, the drainer deletes the file and releases the lease.
5. The drainer runs until the store is empty or backoff is active, and then exits.

Only the drainer contains Azure Monitor logic.
The exporter, its storage, its blob leases, and its retry behavior exist only in the drainer process.
Ordinary commands do not check lock ownership before launch.
Concurrent launches are acceptable. The drainer lock follows the dotnetup named-mutex pattern. On platforms where that lock is advisory, two drainers for the same store can occasionally run at the same time. The file leases then prevent most double processing, and the remaining duplicates are accepted.

OTLP and metrics are out of scope.
When the user configures OTLP, the producer keeps its current OTLP export and flush behavior.

```mermaid
flowchart LR
    C[Ordinary CLI command] --> Q[Central store]
    C --> O[Configured OTLP exporter]
    C --> L[Start detached send-telemetry]
    L --> K{Drainer lock for this store}
    K -- held by another drainer --> X[Exit]
    K -- acquired --> F[Lease file and convert to activities]
    Q --> F
    F --> E[Azure Monitor exporter in drainer]
    E --> A[Azure Monitor]
    E --> D[Delete file and release lease]
```

## Consequences

### Benefits

- Commands do not wait for Azure Monitor delivery in local or CI use.
- Commands do no Azure Monitor network work while they run.
- Exit cost becomes a short local store write plus one process launch, independent of the network.
- A failed command does not wait for failure telemetry to upload.
- The producer has no Azure Monitor configuration. The CI exit mode, the failure exit mode, the in-command drain, and their switches are removed.
- Upload, retry, backoff, and lease code has one owner in one process. Tests of that code do not depend on command timing.
- The exporter storage and its blob leases are used only by the drainer. Producers and drainers do not compete for exporter leases.
- The drainer has no short time budget, so it can finish uploads that a command exit abandons today.

### Costs and risks

- **Process launch on each command.** Each telemetry-enabled command starts a process, also when the lock is held. Tools that run `dotnet` often, such as IDE extensions, can start many drainers. Most of them exit after a failed lock attempt. Because the design tolerates more than one drainer, a failure to suppress a launch costs one short process, not incorrect delivery. The specification requires a measured exit budget and a cheap drainer entry point.
- **Command re-resolution.** The detached `dotnet send-telemetry` launch goes through the `dotnet` host and SDK resolution again. This is accepted. A dedicated Native AOT drainer binary is a candidate to reduce this cost later.
- **CPU after the command.** The drainer uses CPU and network after the command exits. In CI, this work can run at the same time as the next pipeline step.
- **Loss at teardown.** A detached process can stop at machine shutdown, container teardown, or the end of a CI job. CI agents can stop orphaned processes at the end of a job. Later commands in the same job send earlier data, so the data from the last commands has the highest risk. Some CI telemetry loss is accepted.
- **Exporter lease delay and duplicates.** If a drainer stops during an upload, the exporter keeps the affected blobs leased for 180 seconds. A later drainer sends them after the lease expires. A drainer that stops after the exporter accepts activities and before it deletes the central-store file causes the file to be processed again. These delays and duplicates are accepted.
- **Duplicate drainers.** On platforms where the drainer lock is advisory, two drainers for the same store can occasionally run at the same time. File leases limit the effect. The remaining duplicates are accepted.
- **Files in use.** A running drainer keeps SDK files open. The drainer runs as long as it needs to drain the store, so on Windows it can block an SDK update or uninstall for longer.
- **Delayed delivery.** Telemetry from one command can be sent by a later command or by a different SDK version. The central-store record format and retry state become cross-version contracts.
- **Local data lifetime.** A durable queue keeps command telemetry on disk longer. Privacy review must include local persistence.
- **SDK-owned store.** The SDK owns the central-store format, its file leases, retention, and quota. The drainer uses the upstream exporter without new exporter modes.

OTLP keeps its producer-side flush cost.
That cost occurs only when the user configures OTLP, and is out of scope.

## Alternatives considered

| Alternative | Reason not selected |
|---|---|
| Keep the in-command drain and tune budgets | This is the current approach. Each change fixes one symptom and adds a rule. It does not meet either goal. |
| Upload synchronously before exit | Adds network latency to each command. |
| Check queue or lock state before launch | Duplicates sender logic in each command. The decision is stale before the sender starts, because another sender can finish or start. The sender must check again. This alternative saves a process launch when another sender is active, at the cost of more producer logic. |
| Install a service or scheduled task | Adds installation, lifecycle, permission, and resource costs that are too large for the need. |
| Use a storage directory for each command | Makes isolation easier but makes recovery across invocations and SDK versions harder. |
| Delete local data before upload | Loses telemetry when the drainer stops or the request fails. Azure CLI uses this approach. |
| Producers persist through the upstream exporter storage | Puts Azure Monitor exporter configuration, storage, and blob leases in every command. Producers and drainers then compete for the same exporter leases. Needs new persist-only and send-and-exit exporter modes. |
| Write an SDK-owned uploader | Gives full control, but brings back the forked code that #56274 removed. The drainer uses the upstream exporter instead. |
| Guarantee exactly one drainer | Needs a lock that is mandatory on all platforms and file systems. Advisory locks on Unix-like platforms cannot give this guarantee. The design tolerates duplicate drainers instead. |

## Open decisions

| Question | Required decision |
|---|---|
| Drainer entry point | The launch re-resolves `dotnet send-telemetry` through the host. Decide whether to add a dedicated Native AOT drainer binary to lower launch cost. |
| Exit budget | Set a short, measured budget for the store write and launch at command exit, for the managed and Native AOT CLIs. |
| Launch suppression | Decide whether frequent invocations need a cheap launch limit, based on measured launch cost. Duplicate drainers are tolerated, so this is an optimization, not a correctness requirement. |
| Lock identity | Decide whether the drainer lock identity must include the drainer assembly name or version. Adopt this only if it meets a stated functional requirement that the store options alone do not meet. |
| Retry and backoff | Define backoff after network failure, so that an offline machine does not attempt a connection for each command. |
| CI tail | Decide whether to document an explicit final `dotnet send-telemetry` step for CI jobs that need the data from the last commands. |
| Quotas | Choose disk quota, retention, poison-record handling, and eviction. |
| Opt-out and pending data | Opt-out is an environment variable for each process. Decide what happens to records that an earlier, enabled invocation persisted. |
| Destination | Confirm how each record identifies its destination without storing credentials. |
| Sender health | Define the bounded diagnostics that measure loss, duplication, delay, and backlog during migration. |

## Related documents

- [Out-of-process telemetry sending specification](spec.md)
- [Current SDK telemetry behavior](../../project-docs/telemetry.md)
