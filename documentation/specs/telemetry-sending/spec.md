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
2. **Centralize the cost and complexity of sending telemetry.** Upload, retry, backoff, exporter storage, retention, and quota enforcement occur only in the sender. Producers have no Azure Monitor configuration and no CI or exit-code branches.

A change that keeps a network wait or network work in a command, or that adds a delivery mode next to the current modes, does not meet these goals.

## Scope

In scope:

- Command telemetry that the CLI currently sends to Azure Monitor.
- Local persistence to an SDK-owned central store.
- The hidden `dotnet send-telemetry` command.
- Detached launch from the managed CLI and Native AOT CLI.
- Drainer lock, file leases, upload, backoff, retention, and quota behavior.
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

**Sender** (also **drainer**). A `dotnet send-telemetry` process. The sender is the only process that contains Azure Monitor exporter logic.

**Outbound store** (also **central store**). The SDK-owned directory of record files that producers write and senders read. It is separate from the Azure Monitor exporter storage.

**Store key.** The set of options that select which outbound store and destination a sender drains, for example the canonical store root and the destination ID.

**Drainer lock.** The exclusive lock for one store key. The sender that holds it is the **lock owner**.

**File lease.** An exclusive OS file lock that a sender holds on one record file while it processes that file.

## Producer behavior

When telemetry is enabled, a producer performs these steps:

1. Create telemetry with the existing event names and per-command meaning.
2. Filter fields through the approved persisted-event contract.
3. Write the records to the outbound store.
4. If the user configured OTLP, export through the existing OTLP exporter.
5. If the producer is an ordinary command, start the sender without a wait, after step 3.

A producer does not load, configure, or flush the Azure Monitor exporter, and does not open the exporter storage.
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
    participant L as Drainer lock
    participant E as Azure Monitor exporter (in sender)
    participant A as Azure Monitor

    C->>Q: Write approved records
    opt OTLP is configured
        C->>O: Export events
    end
    C->>S: Start sender without a wait
    C-->>U: Return command result
    S->>L: Try to get the lock for the store key without a wait
    alt Another sender has the lock
        L-->>S: Lock not available
        Note over S: Exit
    else Lock acquired
        L-->>S: Lock granted
        S->>S: Check backoff state
        S->>Q: Run preparation handlers
        loop Each record file without an active lease, until empty or backoff
            S->>Q: Lease file (exclusive file lock)
            S->>E: Convert records to activities and export
            E->>A: Upload, with exporter retry and storage
            E-->>S: Activities processed
            S->>Q: Delete file and release lease
        end
        S->>L: Release lock
    end
```

### Exit-path budget

At exit, a producer does only local work for telemetry delivery:

- Write pending records to the outbound store.
- If the producer is an ordinary command, start the sender.

The store write has a short, fixed budget. The time does not depend on endpoint latency, endpoint availability, CI state, or the exit code.
Use one store-write policy for the managed CLI, the Native AOT CLI, and the MSBuild logger.
A persistent MSBuild server writes each build's records to the outbound store and does not start network work.

The current local successful exit waits up to 100 milliseconds for persistence.
The new exit adds a process launch.
Before the producer change ships, measure the store write plus launch on Windows, Linux, and macOS, for the managed CLI and Native AOT CLI.
Record the budget in this specification.
The median exit cost of a successful local command must not increase compared with the current design.
The sender has no comparable budget. See [Sender lifetime](#sender-lifetime).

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

The outbound store is an SDK-owned central store. Producers write record files to it without the Azure Monitor exporter.
The sender converts stored records to `Activity` objects and exports them through the upstream Azure Monitor exporter in its ordinary mode.
The exporter storage, its blob leases, and its retry behavior exist only in the sender process.
No new exporter modes are needed.

The store must meet these requirements:

- Store data under the user-profile telemetry root, shared across SDK versions.
- Keep data out of project and repository directories.
- Use immutable, versioned records with stable record or batch IDs.
- Write each record file completely before it becomes visible to senders, for example by a write to a temporary name and a rename.
- Let one sender recover records from earlier invocations and SDK versions.
- Protect each file with a file lease while a sender processes it (see [File leases](#file-leases)).
- Delete a record file only after the exporter has processed its activities, or after an explicit discard decision.
- Enforce retention and disk quota also when the network is not available.
- Discard expired records without an upload attempt.
- Keep records with an unsupported newer version for a compatible sender, within retention limits.

### File leases

The sender leases a record file with an exclusive OS file lock before it reads the file.
The sender holds the lease while it converts the records to activities and while the exporter processes them.
After the exporter processes the activities, the sender deletes the file and releases the lease.
After that point, the exporter owns delivery, retry, and its own storage of those activities.

If the sender stops while it holds a lease, the OS releases the lock.
A later sender can then open the file and process it again.
A file that another process holds open is skipped, not waited for.
This can send the same records more than once. That duplication is accepted.
File leases protect individual central-store files. They do not replace the drainer lock.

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
The launch of `dotnet send-telemetry` goes through the `dotnet` host and SDK resolution again. This cost is accepted.
Use the entry point with the lowest measured launch cost. The Native AOT CLI is the preferred candidate.
A dedicated Native AOT drainer binary is a candidate for later, if measurement shows that re-resolution through the host is too expensive.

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
2. Compute the store key. Try to get the drainer lock for that key without a wait. If another process has the lock, exit.
3. Read backoff state.
4. Run registered preparation handlers.
5. If backoff is not active, process record files one at a time: lease the file, convert its records to activities, export them through the Azure Monitor exporter, then delete the file and release the lease.
6. When no unleased record files remain, or backoff becomes active, flush the exporter and save retry state and sender health diagnostics.
7. Release the drainer lock and exit.

Each sender with the lock tries to send queued records, unless backoff is active.
If the store is empty and no preparation handler creates records, the sender makes no upload request.

### Sender lifetime

The sender has no short time budget. It runs as long as it needs to drain the store, and then exits.
The sender stops when the store has no unleased records, when backoff becomes active, or when retention removes the remaining records.
Each network request has a timeout, so an unreachable endpoint cannot keep the sender running without progress.
A long-running sender keeps SDK files open. On Windows, this can delay an SDK update or uninstall. This cost is accepted.

### Preparation handlers

The initial implementation registers no preparation handler.
The handler contract lets a later feature add records to the outbound store before upload.

A preparation handler must:

- Run only while the sender has the drainer lock.
- Write immutable records through the outbound store contract.
- Keep its source data until the outbound store durably owns the corresponding record.
- Support recovery after termination between record creation and source cleanup.
- Fail without preventing upload of other records.

### Upload

The sender streams records with bounded memory and uses a timeout for each request.
The sender gives activities to the upstream Azure Monitor exporter. The exporter's retry, storage, and blob leases apply inside the sender only.
If a sender stops during an upload, the exporter keeps the affected blobs leased for 180 seconds. A later sender sends those blobs after the lease expires. This delay is accepted.
The sender honors retry guidance from the endpoint and limits retries of poison records.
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

### Drainer lock

Follow the dotnetup locking pattern: a scoped, named mutex with a stable name, held for the whole pass and released on exit (see [dotnetup installation tracking](../../general/dotnetup/designs/installation-tracking.md#concurrency--locking)).
Derive the lock name from the store key, not from a single global name.
The store key includes every option that changes which store or destination the sender drains, for example the canonical store root (including `DOTNET_CLI_TELEMETRY_STORAGE_PATH`) and the destination ID.
Senders for different store keys can run at the same time. Senders for the same store key coordinate through the lock across all SDK versions.
Whether the lock identity must also include the sender assembly name or version is an open decision. Add it only for a stated functional requirement that the store key does not meet.

On Unix-like platforms, the lock is advisory and can fail on some file systems. Two senders for the same store key can then run at the same time. This is accepted. File leases prevent most double processing, and delivery already allows duplicates.
Do not use file existence, process IDs, unlink-on-close, or `DeleteOnClose` as ownership.
Keep the drainer lock separate from producer writes. Producers never take the drainer lock or a file lease.
Do not hold a producer write lock during network I/O.
File leases protect individual record files if a sender stops during a pass. A file lease does not replace the drainer lock.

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
Some loss of CI telemetry, and some duplicate delivery, is accepted.
A job that needs those records can run `dotnet send-telemetry` as its last step and wait for it.

## Sender health

The sender writes a bounded health record to the outbound store at the end of each pass in which it had the lock.
The next pass uploads that record.
The health record contains only counts and durations:

- Records uploaded, rejected, expired, and discarded by quota.
- Records remaining, and the age of the oldest record.
- Pass duration, and the number of record files skipped because another sender held their lease.
- Backoff state and the number of failed requests.

The health record must not contain payloads, paths, or user data.
These records are the data source for the migration comparison.

## Delivery semantics

Delivery is best effort, with possible loss and duplication.
These events can send a record more than once:

- A sender stops after the exporter accepts activities and before it deletes the central-store file.
- Two senders for the same store key run at the same time on a platform with advisory locks.

A sender that stops during an upload can delay delivery of the affected exporter blobs by up to 180 seconds.
Expired, over-quota, permanently rejected, or poison records can be discarded.
Stable record or batch IDs help investigation. The design does not assume server-side deduplication.

Telemetry failures must not change command results.
Diagnostics must not contain raw payloads or sensitive paths.
Corrupt data must not cause upload of unvalidated data or an unbounded retry loop.

## Migration

1. Measure the current exit cost and the launch cost of each candidate sender entry point.
2. Add the hidden `send-telemetry` command, the drainer lock, file leases, backoff, and sender health records.
3. Add the SDK-owned central store and the producer record writer.
4. Make producers write records to the central store and start the sender. Remove the Azure Monitor exporter from producers.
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

- Producers do not load or configure the Azure Monitor exporter, and have no CI or exit-code branches.
- No producer starts, owns, or stops a network drain.
- The producer store-write budget does not depend on CI state. `DOTNET_CLI_TELEMETRY_SHUTDOWN_TIMEOUT_MS` does not affect Azure Monitor.
- Upload, retry, backoff, exporter storage, and lease code exists only in the sender.

Delivery and correctness:

- Producers write records to the outbound store and do no upload when persistence fails.
- Configured OTLP export still receives producer events.
- Each ordinary command starts the sender. The commands that are not ordinary commands do not start the sender.
- The sender starts without inherited interactive handles, OTLP configuration, or extension configuration.
- When senders for the same store key run at the same time on Windows, one sender drains and the others exit without network work. On Unix-like platforms, concurrent senders for the same store key do not process a leased file twice.
- Senders for different store keys can drain at the same time.
- A sender skips a record file that another sender has leased, and processes it after the lease is released without deletion.
- A sender sends records from earlier invocations and SDK versions only to destinations that its build approves.
- An empty queue with no preparation output causes no upload request.
- A sender runs until the store has no unleased records or backoff is active, and then exits.
- With backoff active, senders make no network request.
- Termination before and after lease, export, and deletion does not lose the only durable copy of a record before the exporter processes it.
- A test preparation handler can add records that the same pass uploads.
- Opt-out prevents producer writes and sender launch for that invocation.
- Sender health records contain only counts and durations.
- Corrupt state, full disks, permission failures, read-only profiles, and unsupported versions do not affect command results.
- The managed CLI, Native AOT CLI, and MSBuild logger entry points work without shared initialization assumptions.
