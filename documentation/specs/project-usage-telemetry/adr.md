# ADR: Per-project features and usage telemetry

## Status

**Proposed.** This decision depends on the [out-of-process telemetry sender draft](https://github.com/dotnet/sdk/pull/57490).
Validate the sender before enabling project telemetry delivery.
The [implementation specification](spec.md) defines the collection and handoff requirements.
This proposal does not grant privacy approval or change SDK telemetry consent.

## Context

Command telemetry describes individual operations, such as command selection, duration, and exit status.
Project telemetry answers different questions:

- Which frameworks, runtime identifiers, SDK versions, capabilities, and dependencies do projects use?
- What types of files and references do projects contain?
- How often does the SDK observe the same project?

Sending the full project description after each command repeats data.
Waiting for a complete UTC day delays delivery, especially for short-lived environments.
Periodic project reports reduce repetition without requiring a complete day.
Analysts must distinguish unique projects, repeated reports, and observed build activity.

MSBuild can collect observations in child processes and persistent servers.
The sender draft defines a preparation phase under its send lock.
Use that phase instead of launching a second uploader for project data.

## Decision

Collect approved project observations locally.
During sender passes, prepare new reports for projects with pending data at approximately two-hour intervals.
Use the normal outbound store and upload path.
The interval applies to each project, not to the sender as a whole.
It does not delay ordinary command events or retries of queued reports.
Current-day observations are eligible. No timer or midnight boundary starts a sender.

Use the same approved `ProjectId` on project reports and applicable command events.
Agree on its derivation, lifetime, and correlation scope with Visual Studio and VS Code.
Evaluate solution project GUIDs as one option. Do not require solution membership.
A path hash from a prototype is not an approved identity.

Collect approved project and item extensions, file counts, local file lists, reference names and extensions, output types, capabilities, TFMs, and RIDs.
Collect transitive package and framework references with their resolved version information and target context.
Evaluate file-based-program status and publish and trimming properties before adding them to the schema.
Do not add separate project flavor, project kind, or target-platform dimensions.
Keep platform qualifiers that are part of a TFM.
Preserve the SDK version of the producer in the telemetry envelope. Do not substitute the sender version.

Filter data before it enters any project telemetry log, event, or store.
Keep distinct-file tokens local unless privacy review approves a specific outbound representation.
Do not export raw paths or contents.
The sender freezes due data and adds an immutable report to the outbound store.
Clear only the observations covered by the report, and only after the outbound store owns it durably.

```mermaid
flowchart LR
    B[MSBuild collection point] --> V[Consent and privacy checks]
    V --> D[Pending observations]
    L[Sender lock owner] --> H[Project preparation handler]
    D --> H
    H --> Q[Durable outbound store]
    Q --> C[Clear covered observations]
    C --> U[Normal sender upload]
```

## Consequences

The design reduces repeated project data but adds a mutable store and a recoverable handoff.
Storage and schema changes must support concurrent writers and side-by-side SDK versions.
Reporting depends on later sender passes and can expire without delivery.
Review local retention, outbound data, and linkage across observations before release.
The [specification](spec.md#decisions-required-before-release) lists the remaining policy and deployment decisions.

## Alternatives considered

| Alternative | Reason not selected |
|---|---|
| Send project features after each build | Repeats data and makes project prevalence harder to separate from build frequency. |
| Report only completed UTC days | Delays current-day reporting and needs a later process to send short-lived CI data. |
| Aggregate only on the service | Transmits observations that local aggregation can omit. |
| Keep observations in process memory | Loses cross-invocation state and depends on graceful exit. |
| Keep a separate project exporter | Duplicates launch, locking, and upload logic. |
| Merge observations in the outbound store | Mixes mutable state with immutable delivery records and complicates recovery. |

## Related documents

- [Project usage specification](spec.md)
- [Out-of-process telemetry sender draft](https://github.com/dotnet/sdk/pull/57490)
- [Current SDK telemetry behavior](../../project-docs/telemetry.md)
