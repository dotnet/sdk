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
- Bound memory use, request duration, sender lifetime, disk use, and retry behavior.
- Support the managed CLI, the Native AOT CLI, and MSBuild logger entry points.
- Delivery is best effort, with possible loss and duplication.

## Decision

Separate telemetry capture from Azure Monitor delivery.

1. Ordinary CLI commands persist Azure Monitor telemetry to the local outbound store and do no Azure Monitor network work.
2. Each ordinary telemetry-enabled command starts the hidden `dotnet send-telemetry` command as a detached process.
3. The sender tries to get an exclusive send lock without waiting. If another sender has the lock, the new sender exits.
4. The lock owner uploads the stored telemetry, records the results, and exits.

The outbound store is the existing shared Azure Monitor exporter storage, unless the specification finds a requirement that it cannot meet.
Ordinary commands do not check lock ownership before launch.
Concurrent launches are acceptable because only one sender sends.

OTLP and metrics are out of scope.
When the user configures OTLP, the producer keeps its current OTLP export and flush behavior.

```mermaid
flowchart LR
    C[Ordinary CLI command] --> Q[Local outbound store]
    C --> O[Configured OTLP exporter]
    C --> L[Start detached send-telemetry]
    L --> K{Send lock}
    K -- held by another sender --> X[Exit]
    K -- acquired --> U[Upload stored records]
    Q --> U
    U --> A[Azure Monitor]
```

## Consequences

### Benefits

- Commands do not wait for Azure Monitor delivery in local or CI use.
- Commands do no Azure Monitor network work while they run.
- Exit cost becomes local persistence plus one process launch, independent of the network.
- A failed command does not wait for failure telemetry to upload.
- The producer has one Azure Monitor configuration. The CI exit mode, the failure exit mode, the in-command drain, and their switches are removed.
- Upload, retry, backoff, and lease code has one owner in one process. Tests of that code do not depend on command timing.

### Costs and risks

- **Process launch on each command.** Each telemetry-enabled command starts a process, also when the lock is held. Tools that run `dotnet` often, such as IDE extensions, can start many senders. The specification requires a measured exit budget and a cheap sender entry point.
- **CPU after the command.** The sender uses CPU and network after the command exits. In CI, this work can run at the same time as the next pipeline step.
- **Loss at teardown.** A detached process can stop at machine shutdown, container teardown, or the end of a CI job. CI agents can stop orphaned processes at the end of a job. Later commands in the same job send earlier data, so the data from the last commands has the highest risk.
- **Files in use.** A running sender keeps SDK files open. On Windows, this can block an SDK update or uninstall. The specification bounds sender lifetime.
- **Delayed delivery.** Telemetry from one command can be sent by a later command or by a different SDK version. The store format and retry state become cross-version contracts.
- **Local data lifetime.** A durable queue keeps command telemetry on disk longer. Privacy review must include local persistence.
- **Upstream dependency.** If the store remains the upstream exporter storage, the producer needs a persist-only exporter mode, and the sender needs a send-and-exit mode. These modes need coordination with the Azure SDK team.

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
| Delete local data before upload | Loses telemetry when the sender stops or the request fails. Azure CLI uses this approach. |
| Write an SDK-owned store and uploader | Gives full control, but brings back the forked code that #56274 removed. Use only if the upstream exporter cannot support the required modes. |

## Open decisions

| Question | Required decision |
|---|---|
| Store and transport | Use upstream exporter storage with new persist-only and send-and-exit modes, or an SDK-owned store. |
| Sender entry point | Select the entry point with the lowest launch cost, for example the Native AOT CLI when it is available. |
| Exit budget | Set a measured budget for persistence and launch at command exit, for the managed and Native AOT CLIs. |
| Launch suppression | Decide whether frequent invocations need a cheap launch limit, based on measured launch cost. |
| Retry and backoff | Define backoff after network failure, so that an offline machine does not attempt a connection for each command. |
| CI tail | Decide whether to document an explicit final `dotnet send-telemetry` step for CI jobs that need the data from the last commands. |
| Quotas | Choose disk quota, retention, poison-record handling, and eviction. |
| Opt-out and pending data | Opt-out is an environment variable for each process. Decide what happens to records that an earlier, enabled invocation persisted. |
| Destination | Confirm how each record identifies its destination without storing credentials. |
| Sender health | Define the bounded diagnostics that measure loss, duplication, delay, and backlog during migration. |

## Related documents

- [Out-of-process telemetry sending specification](spec.md)
- [Current SDK telemetry behavior](../../project-docs/telemetry.md)
