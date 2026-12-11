# Specification: Out-of-process telemetry sending

## Status

**Proposed.**

This specification implements the [out-of-process telemetry sending ADR](adr.md).
It defines three foundations:

1. CLI commands write telemetry to a local outbound store.
2. CLI commands start a detached background command.
3. The background command sends the stored telemetry.

## Goals

The [ADR](adr.md#goals) defines two goals. Each requirement in this specification supports one or both goals.

1. **Remove telemetry from the main user experience.** A command does not wait for Azure Monitor delivery and does no Azure Monitor network work. This applies to local and CI use, and to successful and failed commands.
2. **Centralize the cost and complexity of sending telemetry.** Upload, retry, backoff, leases, retention, and quota enforcement occur only in the sender. Producers have one Azure Monitor configuration with no CI or exit-code branches.

A change that keeps a network wait or network work in a command, or that adds a delivery mode next to the current modes, does not meet these goals.

## Scope

In scope:

- Command telemetry that the CLI currently sends to Azure Monitor.
- Local outbound persistence.
- The hidden `dotnet send-telemetry` command.
- Detached launch from the managed CLI and Native AOT CLI.
- Send lock, upload, backoff, retention, and quota behavior.
- Sender health diagnostics.
- Removal of in-command Azure Monitor sending, in local and CI use.
- An extension point that lets later features add records before upload.

Out of scope:

- OTLP export and metrics. Metrics export only through OTLP today.
- Changes to the meaning of existing command events.
- Replay of stored Azure Monitor records to OTLP.
- A daemon, OS service, or scheduled task.
- A change to the opt-out mechanism.

## Definitions

**Producer.** A process that creates CLI telemetry. Producers are the managed CLI, the Native AOT CLI, and the MSBuild logger.

**Ordinary command.** A CLI invocation in the managed CLI or Native AOT CLI with telemetry enabled. These invocations are not ordinary commands:

- `dotnet send-telemetry`.
- Tab completion, `dotnet complete`, and the `[suggest]` directive.
- Invocations that do not create the telemetry client.
- MSBuild worker nodes and the MSBuild server process. The CLI process that starts a build is the ordinary command for that build.

**Sender.** A `dotnet send-telemetry` process.

**Lock owner.** The sender that holds the send lock.

## Producer behavior

When telemetry is enabled, a producer performs these steps:

1. Create telemetry with the existing event names and per-command meaning.
2. Filter fields through the approved persisted-event contract.
3. Write Azure Monitor records to the local outbound store.
4. If the user configured OTLP, export through the existing OTLP exporter.
5. If the producer is an ordinary command, start the sender without a wait, after step 3.

A producer must not do Azure Monitor network work.
This requirement applies to startup, timers, `ForceFlush`, `Shutdown`, persistence failure, and all exit codes.
If local persistence fails, drop the record and record only bounded, privacy-safe diagnostics.

Preserve the original event timestamp, resource data, session context, and trace relationships.
Preserve `DOTNET_CLI_TELEMETRY_SESSIONID` correlation.
Do not combine unrelated command sessions into one parent trace.

### Command and sender sequence

```mermaid
sequenceDiagram
    participant U as User or CI
    participant C as CLI command
    participant Q as Outbound store
    participant O as OTLP exporter
    participant S as Detached sender
    participant L as Send lock
    participant A as Azure Monitor

    C->>Q: Persist approved records
    opt OTLP is configured
        C->>O: Export events
    end
    C->>S: Start sender without a wait
    C-->>U: Return command result
    S->>L: Try to get the lock without a wait
    alt Another sender has the lock
        L-->>S: Lock not available
        Note over S: Exit
    else Lock acquired
        L-->>S: Lock granted
        S->>S: Check backoff state
        S->>Q: Run preparation handlers and read records
        alt Records are available and no backoff is active
            S->>A: Upload records
            A-->>S: Acceptance or retry response
            S->>Q: Delete accepted records and save retry state
        else No records, or backoff is active
            Note over S,A: No upload request
        end
        S->>L: Release lock
    end
```

### Exit-path budget

At exit, a producer does only local work for Azure Monitor:

- Write pending records to the outbound store.
- If the producer is an ordinary command, start the sender.

Azure Monitor `Shutdown` and `ForceFlush` complete when local persistence completes.
The time does not depend on endpoint latency, endpoint availability, CI state, or the exit code.
Use one Azure Monitor flush policy for the managed CLI, the Native AOT CLI, and the MSBuild logger.
A persistent MSBuild server writes each build's records to the outbound store and does not start network work.

The current local successful exit waits up to 100 milliseconds for persistence.
The new exit adds a process launch.
Before the producer change ships, measure persistence plus launch on Windows, Linux, and macOS, for the managed CLI and Native AOT CLI.
Record the budget in this specification.
The median exit cost of a successful local command must not increase compared with the current design.

OTLP keeps its current producer-side flush.
That wait occurs only when the user configures OTLP.

## Persisted-event privacy

A durable queue keeps command telemetry on disk longer.
An existing event schema does not prove that each field is safe to persist or to send later.

- Review every queued field, including exception messages, stack traces, resource data, and exporter diagnostics.
- Filter fields before persistence, not only at upload.
- Keep stores under the user's CLI profile with access for that user only.
- Treat leases, temporary files, and quarantined records as sensitive local data.
- Do not describe logical deletion as secure erasure.
- Keep the current consent and non-Microsoft-build defaults. A telemetry session ID is not consent.
- Do not persist endpoint credentials.

## Outbound store

Use the existing shared Azure Monitor exporter storage, unless it cannot meet these requirements.
That storage is already shared by the managed CLI and Native AOT CLI, and already uses leases.
If the store stays upstream, the exporter must support a persist-only mode for producers.
That mode must not start the 50-millisecond drain or the 120-second timer.

The store must meet these requirements:

- Store data under the user-profile telemetry root, shared across SDK versions.
- Keep data out of project and repository directories.
- Use immutable, versioned records with stable record or batch IDs.
- Let one sender recover records from earlier invocations and SDK versions.
- Use recoverable leases while records are sent.
- Delete records only after remote acceptance or an explicit discard decision.
- Persist the retryable remainder before deletion of a partially accepted batch.
- Enforce retention and disk quota also when the network is not available.
- Discard expired records without an upload attempt.
- Keep records with an unsupported newer version for a compatible sender, within retention limits.

A record must contain or reference its original event context.
The sender must not apply its own working directory, session, SDK version, or CI state to an earlier record.
If diagnostics need sender context, label that context as sender context.

### Destination

Each record identifies its destination by a non-secret destination ID, for example the Application Insights resource identity.
A sender uploads only the records whose destination ID matches a destination that the sender's own build approves.
A sender ignores destination overrides from its environment or command line.
Records for other destinations stay until a compatible sender sends them or retention expires.
A build without an approved Azure Monitor destination does not persist Azure Monitor records.

## Detached launch

Each ordinary command starts `dotnet send-telemetry` after it persists its records.
The launch must use a trusted SDK entry point.
It must not resolve user-provided external commands, evaluate user projects, or require elevation.
Use the entry point with the lowest measured launch cost. The Native AOT CLI is the preferred candidate.

The sender process must:

- Run without interactive prompts.
- Not inherit handles or standard streams that keep the parent process or a CI step open.
- Use detached-process behavior that the platform supports.
- Not inherit OTLP configuration or unrelated extension configuration.
- Not use the invoking command's trace as the parent of earlier records.
- Not start another sender.
- Not create ordinary command-usage telemetry for itself.

The parent does not check the lock or the queue before launch.
Telemetry opt-out prevents the launch.
Each producer entry point must work independently. No entry point can assume that another entry point initialized shared telemetry state.

## Sender pass

`dotnet send-telemetry` performs these steps:

1. Check that telemetry is enabled. If telemetry is disabled, exit.
2. Try to get the exclusive send lock without a wait. If another process has the lock, exit.
3. Read backoff state.
4. Run registered preparation handlers.
5. If backoff is not active, upload available records in bounded batches.
6. Save upload results, retry state, and sender health diagnostics.
7. Release the lock and exit.

Each sender with the lock tries to send queued records, unless backoff is active.
If the store is empty and no preparation handler creates records, the sender makes no upload request.

### Sender lifetime

A sender pass has a maximum duration. The specification records the value after measurement.
When the pass reaches the maximum duration, the sender stops new requests, saves its state, and exits.
Remaining records stay for the next pass.
The maximum duration limits how long a sender keeps SDK files open.
This limit is a time limit. The sender does not limit a pass by a fixed record count or byte count.

### Preparation handlers

The initial implementation registers no preparation handler.
The handler contract lets a later feature add records to the outbound store before upload.

A preparation handler must:

- Run only while the sender has the send lock.
- Write immutable records through the outbound store contract.
- Keep its source data until the outbound store durably owns the corresponding record.
- Support recovery after termination between record creation and source cleanup.
- Fail without preventing upload of other records.

### Upload

The sender streams records with bounded memory and uses a timeout for each request.
It honors retry guidance from the endpoint and limits retries of poison records.
The sender identifies remaining work from valid records, not from arbitrary files in the storage directory.
Unrelated, corrupt, or unreadable files must not keep the sender running.
Records that arrive after a pass finds an empty queue stay for the next pass.

## Backoff and locking

After a network failure or a throttling response, the sender saves a backoff time.
Until that time, senders exit after they read backoff state, without a network request.
Increase the backoff after repeated failures, up to a maximum.
A successful upload resets the backoff.
On a machine without network access, at most one connection attempt occurs in each backoff period, independent of the number of commands.

Save retry state separately from records.
Retry state is an optimization, not the source of truth for pending records.
Do not call the last upload attempt a successful delivery.

Coordinate by the canonical user-profile store root across all SDK versions.
Use an OS-held lock on a stable lock file.
Do not use file existence, process IDs, unlink-on-close, or `DeleteOnClose` as ownership.
Support only file systems with verified locking behavior.
Keep the send lock separate from short producer write locks.
Do not hold a producer write lock during network I/O.
Leases protect individual records if a sender stops during a batch. A lease does not replace the send lock.

## Opt-out

`DOTNET_CLI_TELEMETRY_OPTOUT` is an environment variable for each process.
The sender inherits the environment of the command that started it.

- An opted-out command does not persist records and does not start a sender.
- A sender checks its own effective opt-out state before it gets the lock.
- Records that an enabled command persisted stay in the shared store. A later enabled sender can send those records, also when other shells have opt-out set.
- An opted-out command does not delete records that an enabled command persisted.

This behavior matches the current shared storage.
A user who wants to remove pending records can delete the telemetry storage directory.
Document this in [telemetry.md](../../project-docs/telemetry.md).

## CI behavior

CI commands persist records and start the detached sender, the same as local commands.
They do not restore in-command Azure Monitor sending.
Each sender sends records from earlier commands in the same job.
The records from the last commands in a job have the highest risk of loss, because the agent can stop orphaned processes at the end of the job.
A job that needs those records can run `dotnet send-telemetry` as its last step and wait for it.

## Sender health

The sender writes a bounded health record to the outbound store at the end of each pass in which it had the lock.
The next pass uploads that record.
The health record contains only counts and durations:

- Records uploaded, rejected, expired, and discarded by quota.
- Records remaining, and the age of the oldest record.
- Pass duration, and whether the pass reached the maximum duration.
- Backoff state and the number of failed requests.

The health record must not contain payloads, paths, or user data.
These records are the data source for the migration comparison.

## Delivery semantics

Delivery is best effort, with possible loss and duplication.
A crash after remote acceptance and before local deletion can send a record again.
Expired, over-quota, permanently rejected, or poison records can be discarded.
Stable record or batch IDs help investigation. The design does not assume server-side deduplication.

Telemetry failures must not change command results.
Diagnostics must not contain raw payloads or sensitive paths.
Corrupt data must not cause upload of unvalidated data or an unbounded retry loop.

## Migration

1. Measure the current exit cost and the launch cost of each candidate sender entry point.
2. Add the hidden `send-telemetry` command, backoff, sender lifetime, and sender health records.
3. Add the persist-only producer mode, in the upstream exporter or an SDK-owned store.
4. Make producers persist Azure Monitor records and start the sender.
5. Remove the in-command drain, the CI exit mode, and the failure exit mode.
6. Remove the `AppContext` switches and flush budgets that only the old modes need.
7. Use sender health records to compare event volume, delay, loss, and duplication with the current design before the change ships in a release.
8. Keep existing command dashboards and CI correlation valid.

## Acceptance criteria

User experience:

- Ordinary commands make no Azure Monitor network request in local or CI use, for all exit codes.
- With a slow or unreachable Azure Monitor endpoint, command exit time does not increase, in local or CI use.
- In CI without OTLP, command exit does not include a telemetry network wait.
- MSBuild logger shutdown and persistent-server flushes do not wait for Azure Monitor delivery.
- The median exit cost of a successful local command does not increase compared with the current design.
- The sender does not keep the parent process or a CI step open.

Code complexity:

- Producers have one Azure Monitor configuration, with no CI or exit-code branches.
- No producer starts, owns, or stops a network drain.
- Azure Monitor flush budgets do not depend on CI state. `DOTNET_CLI_TELEMETRY_SHUTDOWN_TIMEOUT_MS` does not affect Azure Monitor.
- Upload, retry, backoff, and lease code exists only in the sender.

Delivery and correctness:

- Producers write Azure Monitor records to the outbound store and do no upload when persistence fails.
- Configured OTLP export still receives producer events.
- Each ordinary command starts the sender. The commands that are not ordinary commands do not start the sender.
- The sender starts without inherited interactive handles, OTLP configuration, or extension configuration.
- When senders run at the same time, one sender sends and the others exit without network work.
- A sender sends records from earlier invocations and SDK versions only to destinations that its build approves.
- An empty queue with no preparation output causes no upload request.
- A sender pass stops at the maximum duration and leaves remaining records for the next pass.
- With backoff active, senders make no network request.
- Partial acceptance keeps only the retryable remainder.
- Termination before and after lease, acceptance, and deletion does not lose the only durable copy of a record before acceptance.
- A test preparation handler can add records that the same pass uploads.
- Opt-out prevents producer writes and sender launch for that invocation.
- Sender health records contain only counts and durations.
- Corrupt state, full disks, permission failures, read-only profiles, and unsupported versions do not affect command results.
- The managed CLI, Native AOT CLI, and MSBuild logger entry points work without shared initialization assumptions.
