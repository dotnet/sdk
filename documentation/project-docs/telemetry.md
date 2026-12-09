# .NET SDK Telemetry Documentation

This guide describes the telemetry schema in this SDK checkout, before exporter-specific
conversion. It covers the managed CLI, the Native AOT CLI, and events the SDK
forwards through its MSBuild logger. It does not cover telemetry that external
tools send independently, including [dotnetup](../general/dotnetup/telemetry.md).

## Table of Contents

- [.NET SDK Telemetry Documentation](#net-sdk-telemetry-documentation)
  - [Table of Contents](#table-of-contents)
  - [How to Control Telemetry](#how-to-control-telemetry)
  - [CLI Trace Spans](#cli-trace-spans)
  - [CLI Activity Duration Metrics](#cli-activity-duration-metrics)
  - [Common Properties Collected](#common-properties-collected)
    - [Copilot session correlation](#copilot-session-correlation)
    - [Microsoft-internal user classification](#microsoft-internal-user-classification)
  - [Telemetry Events](#telemetry-events)
    - [Core CLI Events](#core-cli-events)
    - [Run Events](#run-events)
    - [Test Events](#test-events)
    - [Template Engine Events](#template-engine-events)
    - [SDK-Collected Build Events](#sdk-collected-build-events)
    - [MSBuild Engine Telemetry](#msbuild-engine-telemetry)
    - [Container Events](#container-events)
    - [`dotnet new` Command MSBuild Evaluation](#dotnet-new-command-msbuild-evaluation)
  - [How to update this document](#how-to-update-this-document)

## How to Control Telemetry

### Disabling Telemetry

The .NET SDK telemetry can be disabled using the following environment variable:

- **`DOTNET_CLI_TELEMETRY_OPTOUT`**: Set to `1`, `true`, or `yes` to opt-out of telemetry collection
  - Example: `export DOTNET_CLI_TELEMETRY_OPTOUT=1` (Linux/macOS)
  - Example: `set DOTNET_CLI_TELEMETRY_OPTOUT=1` (Windows)
  - Note: this value is defaulted to `true` on non-Microsoft-provided builds of the .NET SDK (e.g. those provided by our Linux Distro partners, through Source Build, etc.)

### Related Environment Variables

- **`DOTNET_NOLOGO`**: Set to `true` to hide .NET welcome and telemetry messages on first run
  - Values: `true`, `1`, or `yes` to mute messages
  - Values: `false`, `0`, or `no` to allow messages
  - Default: `false` (messages are displayed)
  - Note: This flag does not affect telemetry collection itself
- **`DOTNET_CLI_TELEMETRY_SESSIONID`**: Seeds the initial telemetry session ID
  - When set, the CLI uses this value instead of generating a new GUID for the first `TelemetryClient` created in the process
  - This is useful for correlating multiple `dotnet` invocations that belong to the same CI workflow, job, or higher-level user session
  - If not set, the CLI generates a new GUID per process as before

- **`COPILOT_AGENT_SESSION_ID`**: Supplies the executing Copilot session ID for
  [`CopilotAgentSessionId`](#copilot-session-correlation). It does not replace the SDK's own session ID
  or enable telemetry.

- **`DOTNET_CLI_TELEMETRY_DISABLE_TRACE_EXPORT`**: Set to `1`, `true`, or `yes` to disable exporting trace
  telemetry to Azure Monitor (both persistence and upload). OTLP export and the local disk log are
  unaffected. This does not disable telemetry collection itself — use `DOTNET_CLI_TELEMETRY_OPTOUT` for that.

- **`DOTNET_CLI_TELEMETRY_STORAGE_PATH`**: Overrides the base directory used by Azure Monitor to persist trace
  telemetry (see [Telemetry Delivery](#telemetry-delivery)). Defaults to `TelemetryStorageService` under the .NET
  user profile folder (e.g. `~/.dotnet/TelemetryStorageService`). Azure creates its own partitioned subdirectories.

- **`DOTNET_CLI_TELEMETRY_LOG_PATH`**: When set, trace telemetry activities are also written to this path as a
  local JSON log (used for diagnostics and testing). This does not affect Azure Monitor delivery.

### Telemetry Configuration

- **Default Behavior**:
  - For Microsoft official builds: Telemetry is **enabled by default** (opt-out model)
  - For non-Microsoft builds: Telemetry is **disabled by default** (controlled by `MICROSOFT_ENABLE_TELEMETRY` compile flag)

- **Application Insights**: Builds that include the Azure Monitor exporter send traces
  to the configured Application Insights resource by default.

The first-run notice does not gate collection. For example, `dotnet --version` can
emit telemetry without showing the notice. The opt-out setting controls collection
in [`TelemetryClient`](../../src/Cli/dotnet/Telemetry/TelemetryClient.cs).

### OpenTelemetry OTLP Exporter

In addition to the default Application Insights exporter, the SDK can also export telemetry via the [OpenTelemetry Protocol (OTLP)](https://opentelemetry.io/docs/specs/otel/protocol/exporter/). The OTLP exporter is enabled when either of the following conditions is met:

- The SDK-specific `DOTNET_CLI_TELEMETRY_ENABLE_EXPORTER` environment variable is set to `1`, `true`, or `yes`, **or**
- Any of the standard OpenTelemetry OTLP exporter environment variables are set:
  - `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT`, `OTEL_EXPORTER_OTLP_METRICS_ENDPOINT`
  - `OTEL_EXPORTER_OTLP_PROTOCOL`, `OTEL_EXPORTER_OTLP_TRACES_PROTOCOL`, `OTEL_EXPORTER_OTLP_METRICS_PROTOCOL`
  - `OTEL_EXPORTER_OTLP_HEADERS`, `OTEL_EXPORTER_OTLP_TRACES_HEADERS`, `OTEL_EXPORTER_OTLP_METRICS_HEADERS`
  - `OTEL_EXPORTER_OTLP_TIMEOUT`, `OTEL_EXPORTER_OTLP_TRACES_TIMEOUT`, `OTEL_EXPORTER_OTLP_METRICS_TIMEOUT`

  and of course the overall OTel SDK disablement flag OTEL_SDK_DISABLED must not be `true`

When the OTLP exporter is enabled, all standard OpenTelemetry OTLP environment variables (endpoint, protocol, headers, timeout, etc.) are honored by the OpenTelemetry SDK's `OtlpExporterOptions` to configure the export destination.

### Telemetry Delivery

The CLI uses Azure Monitor OpenTelemetry Exporter 1.9.0 or later for trace serialization, persistent storage,
and delivery. [TelemetryClient](../../src/Cli/dotnet/Telemetry/TelemetryClient.cs) registers the exporter through
`AddAzureMonitorTraceExporter`, which installs Azure's shutdown-aware batch processor.

1. **Local invocations.** On orderly shutdown, Azure persists queued trace batches before starting a background
  drain. The SDK sets `Azure.Monitor.OpenTelemetry.Exporter.ShutdownDrainBudgetMilliseconds` to zero, so it does
  not wait for that drain on successful exits. When a command returns a nonzero exit code, the SDK temporarily
  sets the drain budget to 300 ms and calls trace-provider `Shutdown(300)`, giving persistence and background
  delivery a bounded opportunity to finish. This is a maximum requested wait, not a sleep or delivery guarantee.
  The previous drain setting is restored afterward; metrics retain their separate 10-ms shutdown allowance.
  Both managed and Native AOT entry points pass the actual command exit code. A managed fallback can therefore
  use a separate 300-ms trace allowance in each runtime; there is no cross-runtime deadline coordination.
  Normal exports before shutdown remain network-first; this is not synchronous
  persistence of every ended span, and abrupt termination can lose queued spans. An upload already in flight
  can still delay shutdown. Successful local shutdown gives the trace batch processor 100 ms to finalize
  persistence; the zero drain budget prevents waiting for the subsequent upload. This is long enough for a cold
  exporter to complete its atomic file write without reintroducing an unbounded exit delay. Failed-command
  persistence is subject to the 300-ms timeout.
2. **Subsequent invocations.** Azure schedules an eager background drain after a 50-ms startup delay; actual
  start time also depends on thread scheduling and storage work. The two-minute periodic retry timer remains.
  Accepted payloads are deleted; retryable failures remain for later attempts. Storage partitioning, retention,
  leases, and response handling belong to Azure. Blobs written directly into the storage root by the previous
  SDK-owned exporter are not migrated or automatically consumed by Azure's partitioned store. They are left
  untouched; this migration does not delete old telemetry files.

  Azure names each storage sub directory from the instrumentation key, user name, process name, and
  `AppContext.BaseDirectory`. The base directory differs between `dotnet.dll` and `dotnet-aot`, so without an
  override each entry point would drain only its own backlog. The SDK sets the
  `Azure.Monitor.OpenTelemetry.Exporter.StorageSubDirectory` AppContext value to `dotnet-cli` (see
  [Azure/azure-sdk-for-net#62997](https://github.com/Azure/azure-sdk-for-net/issues/62997)). Every entry point
  for a given user then shares one sub directory and drains telemetry that the others persisted.
3. **CI invocations.** The SDK sets `Azure.Monitor.OpenTelemetry.Exporter.DisablePersistOnShutdown` to true and
  calls `Shutdown` with a finite timeout because another invocation may never run. The default CI
  wait budget is five seconds, shared across trace and metric providers. A positive
  `DOTNET_CLI_TELEMETRY_SHUTDOWN_TIMEOUT_MS` can shorten or extend it. That value also configures Azure's
  network timeout. This selects network-first shutdown, not guaranteed ingestion: retryable failures can still
  be persisted, and a timeout can leave telemetry undelivered.
4. **Persistent MSBuild hosts.** A logger finishes a build request with nonterminal `ForceFlush`, allowing the
  same provider to handle later builds. Locally the SDK enables
  `Azure.Monitor.OpenTelemetry.Exporter.PersistOnForceFlush` and gives trace persistence 100 ms; process exit uses
  `Shutdown`. CI uses a bounded network-first flush. A force-flush result is not an ingestion acknowledgment.

These Azure settings are process-wide. OTLP-enabled invocations retain bounded provider shutdown, and the trace
and metric providers share the configured wait budget. This bounds provider waits, not all process-exit work. Azure's
zero drain-wait setting does not control OTLP delivery. Storage failures and abnormal process termination can
still cause data loss; telemetry delivery remains best-effort.

The lifecycle behavior is covered by
[AzureExporterLifecycleTests](../../test/Microsoft.DotNet.Cli.Telemetry.Tests/AzureExporterLifecycleTests.cs)
using the real exporter, isolated storage, and a controlled HTTP transport. The test-only reflection hooks
disable background drains when asserting persisted payloads and are restored after each test. The retained
[CLI subprocess test](../../test/dotnet.Tests/TelemetryTests/PersistentStorageTelemetryE2ETests.cs) checks the
production managed assembly and normal muxer entry point. Live endpoint acceptance tests are skipped unless
explicitly enabled. Set `DOTNET_CLI_TELEMETRY_E2E_ENABLED=true` (or `1`) to send synthetic telemetry to the SDK's
fixed destination, or set `DOTNET_CLI_TELEMETRY_E2E_CONNECTION_STRING` to opt in with another destination.
`DOTNET_CLI_TELEMETRY_E2E_RUN_ID` supplies a correlation ID for
checking downstream ingestion. HTTP acceptance alone does not verify arrival in a destination table.

1.9.0 or later must be leveraged, as older versions did not work well and we requested fixes. Our requested upstream shutdown fixes are documented in
[azure-sdk-for-net#61818](https://github.com/Azure/azure-sdk-for-net/pull/61818) and
[azure-sdk-for-net#62340](https://github.com/Azure/azure-sdk-for-net/pull/62340). They provide lifecycle-scoped
persistence rather than the public persist-only/manual-drain API proposed in
[azure-sdk-for-net#60838](https://github.com/Azure/azure-sdk-for-net/issues/60838).

This pipeline only applies to **trace** telemetry sent to Azure Monitor. Metrics, OTLP export, and the local disk
log are unaffected. Set `DOTNET_CLI_TELEMETRY_DISABLE_TRACE_EXPORT` to disable it.

## CLI Trace Spans

The [CLI telemetry provider](../../src/Cli/dotnet/Telemetry/TelemetryClient.cs) subscribes
to both `dotnet-cli` and `dotnet-cli-perf`. Both activity sources and the
OpenTelemetry resource include the SDK version. The resource service name is
`dotnet-cli`. The spans carry trace and parent IDs, timings, and status. The
[common event properties](#common-properties-collected) are not span attributes.
Spans can have [Microsoft-internal classification tags](#microsoft-internal-user-classification).

| `dotnet-cli` operation name | When recorded | Operation-specific attributes |
| --- | --- | --- |
| `main` | CLI invocation, including the Native AOT bridge. See the [managed](../../src/Cli/dotnet/Program.cs) and [Native AOT](../../src/Cli/dotnet-aot/NativeEntryPoint.cs) entry points. | `process.pid`, `process.exit.code` (integers), `process.executable.name` (`dotnet`), `cli.runtime` (`managed` or `aot`), `command.name` (also used as the display name), and `dotnet.globalJson` (unhashed [host state](#toplevelparsercommand)). Execution determines which attributes are available. |
| `telemetry-setup`, `parse`, `first-time-use`, `invocation`, `confirm-run-from-source` | Provider setup, argument parsing, [first-use setup](../../src/Cli/dotnet/FirstRunExperience.cs), [built-in command invocation](../../src/Cli/dotnet/CommandInvocation.cs), or [confirmation prompt](../../src/Cli/dotnet/InteractiveConsole.cs), respectively. | None. |
| `lookup-external-command`, `resolve-command` | External command lookup and each [resolver attempt](../../src/Cli/dotnet/CommandFactory/CommandResolution/CompositeCommandResolver.cs). | Lookup: `command.name` (the external command name), `sdk.root` (SDK directory, Native AOT only). Resolver: `lookup.type` (resolver type), `lookup.status` (`found` or `notfound`), `lookup.command` (resolved path on success), `lookup.root_path` (the [SDK-bundled tools directory](../../src/Cli/dotnet/CommandFactory/CommandResolution/DotnetToolsCommandResolver.cs), `<sdk>/DotnetTools`, when applicable). These attributes are not hashed. |
| `execute-extensible-command` | Launch of an external command. | None. |
| `hostfxr-initialization`, `coreclr-invocation` | Native AOT invokes the [managed fallback](../../src/Cli/dotnet-aot/ManagedHost.cs). | None. |
| `msbuild` | One build request handled by the [SDK's MSBuild logger](../../src/Cli/dotnet/Commands/MSBuild/MSBuildLogger.cs). | None. The span records the build result as status and contains the forwarded events below. |
| `find-tool`, `execute-tool` | [`dotnet tool exec`](../../src/Cli/dotnet/Commands/Tool/Execute/ToolExecuteCommand.cs) locates and runs a tool. | Both: `tool.package.id`, `tool.package.version` (requested version range or `latest` for lookup, resolved version for execution). Lookup: `tool.exec.kind` (`local` or `one-shot` once selected). Execution: `tool.runner`. |
| `install-tool`, `download-tool-package`, `create-shell-shim` | [Global or tool-path installation](../../src/Cli/dotnet/Commands/Tool/Install/ToolInstallGlobalOrToolPathCommand.cs) and its package and shim steps. | `install-tool`: `tool.package.id` (`PackageId`) and `tool.package.version` (`NuGetVersion`, when resolving a version for an already-installed tool). Other operations: none. |
| `download-tool`, `extract-tool`, `move-global-tool-content`, `update-runtimeconfig`, `execute-local-tool` | Tool [download and extraction](../../src/Cli/dotnet/ToolPackage/ToolPackageDownloader.cs), [installation steps](../../src/Cli/dotnet/ToolPackage/ToolPackageDownloaderBase.cs), or [local tool execution](../../src/Cli/dotnet/Commands/Tool/Run/ToolRunCommand.cs). | None. |
| `create-template-groups`, `get-template-command`, `instantiate-command`, `reparse-for-template`, `create-constraints`, `invoke-template`, `validate-constraints`, `invoker-invoking`, `actual-instantiate-template`, `post-actions` | Template [selection and parsing](../../src/Cli/Microsoft.TemplateEngine.Cli/Commands/create/InstantiateCommand.cs), [constraint setup](../../src/Cli/Microsoft.TemplateEngine.Cli/TemplateListCoordinator.cs), [validation](../../src/Cli/Microsoft.TemplateEngine.Cli/Commands/create/TemplateCommand.cs), and [instantiation and post-actions](../../src/Cli/Microsoft.TemplateEngine.Cli/TemplateInvoker.cs). | None. |

The Native AOT CLI can add the standard `exception` span event to
`lookup-external-command` or `execute-extensible-command` when an exception occurs.
Its string fields are `exception.type`, `exception.message`, and `exception.stacktrace`.
The CLI does not apply the [managed exception event's](#maincatchexceptionexception)
message removal to this event. It has no `dotnet/cli/` prefix or common event properties.

## CLI Activity Duration Metrics

The SDK exports the [`dotnet-cli-perf` duration histogram](../../src/Cli/Microsoft.DotNet.Cli.Utils/Activities.cs)
when OTLP metrics export is configured. Other collectors can subscribe to the same
meter independently. The OTLP meter provider also subscribes to the
[runtime metrics](https://learn.microsoft.com/dotnet/core/diagnostics/built-in-metrics-runtime)
through `OpenTelemetry.Instrumentation.Runtime`. Azure Monitor export in the CLI is
trace-only.

| Meter | Instrument | Type and unit | Tag |
| --- | --- | --- | --- |
| `dotnet-cli-perf` | `dotnet.cli.activity.duration` | `double` histogram, `s` (seconds) | `activity.name` (operation name, not display name) |

When the instrument is enabled, each completed activity from either source
(`dotnet-cli` or `dotnet-cli-perf`) records its duration. Skipped phases
emit no activity. Failed invocations still record their duration.

The `dotnet-cli-perf` activity source contains these spans. They have no
operation-specific attributes.

| Activity | Measured work |
| --- | --- |
| `msbuild-submission` | Synchronous MSBuild invocation, including child/server wait time. For file-based projects, covers `BeginBuild` through `EndBuild`. |
| `release-property-discovery` | Project/solution discovery and `PackRelease` / `PublishRelease` evaluation to choose the default configuration. |
| `project-selection` | Run/test project loading, evaluation when needed, and project-instance creation, including cached snapshots. |
| `device-discovery` | Optional restore, `ComputeAvailableDevices` execution, and reading its results. |
| `test-project-discovery` | Microsoft.Testing.Platform (MTP) outer- and inner-framework project evaluation for automatic device selection. |
| `test-target-framework-discovery` | MTP framework evaluation when `--device` is given without a target framework. |
| `test-environment-discovery` | MTP environment-variable support checks and properties-file preparation before a project build. |

## Common Properties Collected

[`TelemetryCommonProperties`](../../src/Cli/dotnet/Telemetry/TelemetryCommonProperties.cs)
supplies the common properties below. The table shows the exact spelling and case
of each key. Values are strings. Platform-specific
values can be empty, and unavailable values can be null before export.

| Property | Value |
| --- | --- |
| `OS Version` | Operating system version. |
| `OS Platform` | Operating system platform, for example `Windows`, `Linux`, or `OSX`. |
| `OS Architecture` | Operating system architecture, for example `X64` or `Arm64`. |
| `Output Redirected` | `True` or `False`, based on whether standard output is redirected. |
| `Runtime Id` | .NET runtime identifier, for example `linux-x64`. |
| `Product Version` | .NET SDK version. |
| `Telemetry Profile` | Value of `DOTNET_CLI_TELEMETRY_PROFILE`, if set. |
| `Docker Container` | `True` or `False`, based on Docker container detection. |
| `Continuous Integration` | `True` or `False`, based on CI environment detection. |
| `llm` | Detected [assistant environment identifiers](../../src/Cli/dotnet/Telemetry/LLMEnvironmentDetectorForTelemetry.cs), separated by a comma and a space. Null if none are detected. |
| `Current Path Hash` | SHA-256 of the current directory path. |
| `Machine ID` | Cached SHA-256 of a machine MAC address, or a cached generated GUID if the MAC address is unavailable. |
| `Machine ID Old` | Machine identifier from the older, version-specific cache. |
| `devdeviceid` | Stored developer tools device ID. The SDK generates a GUID if none exists, or returns an empty string if it cannot cache the new ID. |
| `Kernel Version` | The runtime's OS description. |
| `Installation Type` | Windows installation type, such as `Client` or `Server Core`. |
| `Product Type` | Windows product SKU as a decimal string. |
| `Libc Release` | GNU libc release, for example `stable`. |
| `Libc Version` | GNU libc version. |
| `SessionId` | SDK telemetry session ID. The CLI uses the supplied ID, the environment seed, or a generated GUID. |
| `CopilotAgentSessionId` | Executing Copilot session ID, normalized as described below. |
| `event id` | New GUID string that the telemetry client generates for each event. |

### Copilot session correlation

`CopilotAgentSessionId` lets SDK telemetry be correlated with the executing Copilot
session. When telemetry is enabled, it reads `COPILOT_AGENT_SESSION_ID` and follows
[Copilot's normalization](https://github.com/github/copilot-agent-runtime/blob/1fc45d2c2a0a978ebbd068e0eec79715cf5dd417/src/native/primitives/crypto_helpers.rs#L23-L62):

| Environment value | Telemetry value |
| --- | --- |
| UUID recognized by Copilot | Original string, including letter case |
| Other nonempty value | SHA-256 of the original UTF-8 bytes, as lowercase hex; no trimming or case normalization |
| Missing or empty | `not_present` |

A missing telemetry field means collection support is unknown, including older SDKs.
`not_present` means no Copilot context was observed, not proof of a human invocation.
A literal `not_present` environment value is hashed. Context is captured before each
event is queued, including in reused MSBuild hosts. Existing telemetry opt-out settings
and the SDK's own `SessionId` are unchanged.

### Microsoft-internal user classification

When telemetry is enabled, the CLI asynchronously determines whether the current user is
internal to Microsoft and enriches trace activities with these tags:

| Tag | Description |
| --- | --- |
| `dotnet.cli.is_microsoft_internal` | Boolean. `true` when a probe finds Microsoft-internal evidence. It is `false` when detection completes without that evidence. The tag is absent if no result is available when the span ends. |
| `dotnet.cli.microsoft_internal_source` | The probe that found the evidence. Emitted only for a positive result. |
| `dotnet.cli.microsoft_internal_alias` | A normalized local account alias when local identity evidence supplies one. Emitted only for a positive result outside CI. |
| `dotnet.cli.microsoft_internal_domain` | A normalized corporate domain when local identity evidence supplies one. Emitted only for a positive result outside CI. |

The detector first uses local OS and account evidence. Outside CI, it can also use
existing GitHub CLI, Copilot CLI, or GitHub-token environment credentials to ask GitHub
whether the authenticated account is a member of the `microsoft` organization. Tokens
are sent only to GitHub's API for that check; they are not cached or added to telemetry.
GitHub logins are not used as telemetry aliases. GitHub identity probes are skipped in
CI, and alias and domain tags are suppressed in CI.

The implementation of this classification is isolated in the AOT-compatible
[`Microsoft.DotNet.Cli.InternalMicrosoft`](../../src/Cli/Microsoft.DotNet.Cli.InternalMicrosoft)
library. It does not reference OpenTelemetry or emit telemetry. Each detection mechanism
implements
[`IInternalMicrosoftDetectionProvider`](../../src/Cli/Microsoft.DotNet.Cli.InternalMicrosoft/Internal/InternalMicrosoftDetectionProvider.cs).
The detector filters providers by platform and CI support, groups them into ordered
stages, and owns orchestration, deadlines, result selection, and caching.

The CLI telemetry adapter maps the classification result to tags on normal CLI
activities. It does not emit separate detector-health activities.

Results are cached for six hours under
`~/.dotnet/internal-microsoft/detector.json` (relative to the configured .NET user
profile). The cache contains the classification, source, CI mode, and timestamp. Outside
CI, it can also contain an optional local alias and domain. The cache never contains
credentials. Failed or timed-out detection is not cached. Probe execution, diagnostics,
and shutdown waiting are bounded. Detection begins after telemetry-provider construction,
is not synchronously awaited during startup, and cannot indefinitely delay command
completion. See
[`InternalMicrosoftDetector`](../../src/Cli/Microsoft.DotNet.Cli.InternalMicrosoft/InternalMicrosoftDetector.cs)
and
[`InternalMicrosoftTelemetry`](../../src/Cli/dotnet/Telemetry/InternalMicrosoft/InternalMicrosoftTelemetry.cs)
for the separate detection and telemetry integration layers.

## Telemetry Events

[`TelemetryClient`](../../src/Cli/dotnet/Telemetry/TelemetryClient.cs) attaches each
event below to the active span as an OpenTelemetry span event. Each event has a name,
timestamp, and tags. Add `dotnet/cli/` to the name shown below to get the full name.
Each event adds its own properties to the [common properties](#common-properties-collected).
Event-specific values are strings, including numbers and booleans. The telemetry
client omits null event-specific values but keeps empty strings. Durations in
event properties are distinct from span timings and metrics.

Unless specified otherwise, a hashed event value uses
[SHA-256 after invariant uppercasing](../../src/Cli/Microsoft.DotNet.FileBasedPrograms/Sha256Hasher.cs).

### Core CLI Events

#### `command/finish`

The [managed CLI](../../src/Cli/dotnet/Program.cs) emits this event from its shutdown path.
The [Native AOT CLI](../../src/Cli/dotnet-aot/NativeEntryPoint.cs) emits it if it
handles the command itself. On fallback, the managed CLI emits the event instead.
The `exitCode` field is the command's numeric exit code as a string.

#### `schema`

[`--cli-schema`](../../src/Cli/dotnet/CliSchema.cs) emits this event after printing
the command schema. The `command` field is the parsed command hierarchy, with
spaces between components. It is not hashed.

#### `toplevelparser/command`

The [parser filter](../../src/Cli/dotnet/Telemetry/TelemetryFilter.cs) emits these hashed
properties when a CLI entry point reports a parse result:

- `verb`: Top-level command name or token. If there is no command, the filter uses
  the active terminating option name, if any, or the empty string.
- `globalJson`: [SDK resolver state][hostfxr-sdk-resolver], if available: `not_found`,
  `valid`, `invalid_json`, `invalid_data`, or `__invalid_data_no_fallback`.
  This is not the path or contents of `global.json`.
- `help`: `true`, only when the active parser action prints help.

[hostfxr-sdk-resolver]: https://github.com/dotnet/dotnet/blob/2bef9ab3a91a1c959dd5a6509cabab0a98abfeca/src/runtime/src/native/corehost/fxr/hostfxr.cpp

#### `sublevelparser/command`

The same [parser filter](../../src/Cli/dotnet/Telemetry/TelemetryFilter.cs) can emit
multiple events for one parse result. Each event has a `verb` and one of the following
property sets. The filter hashes all values, including verbs and booleans.

| When emitted | Extra properties |
| --- | --- |
| Built-in command with a verbosity value | `verbosity` (enum name). |
| `package update` | `vulnerable` (`True` or `False` based on whether `--vulnerable` is present). The verb is `package update`. |
| `new`, `help` | `argument` (first argument token, when present). |
| `add`, `remove`, `list`, `solution`, `nuget` | `argument` (name of the first parsed child command, when present). |
| `workload`, `tool`, `new` | `subcommand` and `argument` (first subcommand and first argument tokens, or empty strings). |
| `build`, `publish` | One event per option with a valid value: `framework`, `runtime`, or `configuration`. `publish` has a second rule for `runtime` and can report it twice. |
| `run`, `clean`, `test` | One event per option with a valid value: `framework` or `configuration`. |
| `pack` | `configuration`, when a valid value is available. |
| `vstest` | One event per option with a valid value: `Platform`, `Framework`, or `logger`. For multiple logger values, the filter joins them with semicolons before hashing. |

#### `commandresolution/commandresolved`

The [composite command resolver](../../src/Cli/dotnet/CommandFactory/CommandResolution/CompositeCommandResolver.cs)
emits this event on successful resolution. `commandName` is hashed.
`commandResolver` is the resolver's type name.

#### `install/reportsuccess`

The [`internal-reportinstallsuccess` command](../../src/Cli/dotnet/Commands/Hidden/InternalReportInstallSuccess/InternalReportInstallSuccessCommand.cs)
reports an SDK installation. `exeName` is the hashed basename supplied by the installer.
This event does not track `dotnet tool install`.

#### `mainCatchException/exception`

The [managed CLI](../../src/Cli/dotnet/Program.cs) emits this event when its outer
catch block handles an unexpected exception. It does not emit the event for expected
command errors handled by the preceding catch block. `exceptionType` is the type
name. `detail` contains exception types and stack traces, including inner
exceptions, without exception messages. Neither property is hashed.

### Run Events

#### `run`

The [managed run command](../../src/Cli/dotnet/Commands/Run/RunCommand.cs) emits
this event after selecting the target command and before launching it.
[`RunTelemetry`](../../src/Cli/dotnet/Commands/Run/RunTelemetry.cs) defines these properties:

| Property | Value |
| --- | --- |
| `app_type` | `file_based` or `project_based`. |
| `project_id` | SHA-256 of the file app's entry-point path, or of the project path. For a project, the CLI uses a path relative to the repository root when available. It does not normalize the casing before hashing. |
| `sdk_count` | SDK directive count for file-based apps, with a default of `1`. Project-based apps report `1`. |
| `package_reference_count`, `project_reference_count` | Counts of package and direct project references. Project-based runs report `0` if they skip the build or if telemetry evaluation fails. |
| `launch_profile_requested` | `none` for `--no-launch-profile`, `explicit` for a named profile, `default_used` for an implicitly applied profile, or `false` when no profile applies. |
| `launch_profile_is_default` | `true` if the profile name is `(Default)`, ignoring case. Otherwise `false`. Present for `explicit` and `default_used` only. The event does not include the profile name. |
| `additional_properties_count` | Additional property directive count, for file-based apps only. |
| `used_msbuild`, `used_roslyn_compiler` | `true` or `false` for file-based apps only. These record whether the CLI performed a full MSBuild build or directly invoked the compiler, respectively. |

### Test Events

#### `test/artifact-post-processing`

Microsoft.Testing.Platform mode in `dotnet test` emits
[this event](../../src/Cli/dotnet/Commands/Test/MTP/ArtifactPostProcessingTelemetry.cs)
after the post-processing job loop if it planned at least one job.

- `jobs_planned`, `jobs_executed`, `jobs_failed`: Counts of planned, attempted,
  and failed post-processing jobs.
- `artifact_count`: Count of input artifacts across all planned groups.
- `kinds`, `extensions`: Sorted, distinct, semicolon-separated artifact kinds and
  fallback file extensions. The source defines the allowlists and uses `other` for
  unrecognized values. Neither field contains filenames, paths, or artifact contents.
- `duration_ms`: Wall-clock time spent post-processing, in whole milliseconds.

### Template Engine Events

#### `template/new-install`

The [template package coordinator](../../src/Cli/Microsoft.TemplateEngine.Cli/TemplatePackageCoordinator.cs)
emits this event when it processes a `dotnet new install` request.
`CountOfThingsToInstall` is the number of requested template packages.

#### `template/new-create-template`

The [template invoker](../../src/Cli/Microsoft.TemplateEngine.Cli/TemplateInvoker.cs)
emits this event when a template creation attempt leaves its `try` block.

- `language`: Template language, if available.
- `argument-error`: Always `False` at this emission site. Earlier argument validation
  errors do not reach the site.
- `template-name`: Hashed template identity.
- `template-short-name`: Hashed comma-joined list of short names, if available.
- `package-name`, `package-version`: Hashed package identifier and version, if available.
- `framework`, `auth`: Valid template choices, only for Microsoft-authored templates.
  The invoker hashes each choice and joins multiple hashes with semicolons.
- `is-template-3rd-party`: `True` if the template author is not `Microsoft`
  (case-insensitive), otherwise `False`.
- `create-success`: `False` for a caught creation exception, otherwise `True`. This
  field does not reflect the returned command status.

### SDK-Collected Build Events

[`MSBuildLogger`](../../src/Cli/dotnet/Commands/MSBuild/MSBuildLogger.cs) forwards
only the allowed events in this section and the next two sections. It can run in the
CLI, a child process, or a persistent MSBuild server. It keeps the `msbuild` span open
through logger shutdown to capture the final `build` event after `BuildFinished`.

For the entries produced by [`AllowEmptyTelemetry`](../../src/Tasks/Microsoft.NET.Build.Tasks/AllowEmptyTelemetry.cs),
the task sends evaluated MSBuild values. It uses the literal string `null` for empty
values after any required hashing.

#### `msbuild/roslyn/compilercache`

[Roslyn's compiler output cache][roslyn-compiler-cache] reports this event when
the cache is enabled and the `Csc` or `Vbc` MSBuild task uses the compiler server.

- `cachestatus`: Cache lookup result: `hit` or `miss`
- `storeresult`: Cache store result: `none`, `stored`, `skippedrace`, `skippedexists`, or `failed`
- `compileresult`: `succeeded` or `failed`, omitted on a cache hit
- `language`: Compiler language: `C#` or `Visual Basic`
- `keycomputems`: Milliseconds spent computing the deterministic cache key
- `restorems`: Milliseconds spent attempting to restore a cached result
- `storems`: Milliseconds spent storing the result, omitted when no store was attempted
- `compilems`: Milliseconds spent compiling and emitting on a cache miss, omitted on a hit

[roslyn-compiler-cache]: https://github.com/dotnet/dotnet/blob/2bef9ab3a91a1c959dd5a6509cabab0a98abfeca/src/roslyn/src/Compilers/Server/VBCSCompiler/CompilerServerTelemetry.cs

#### `msbuild/targetframeworkeval`

The [target framework telemetry target](../../src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.TargetFrameworkInference.targets)
runs after the unsupported-framework check. Its properties are:

- `TargetFrameworkVersion` (the target framework moniker), `RuntimeIdentifier`,
  `TargetPlatformIdentifier`, and `OutputType`.
- `SelfContained`, `UseApphost`, `UseArtifactsOutput`, `UseMonoRuntime`, `PublishAot`,
  `PublishTrimmed`, `PublishSelfContained`, `PublishReadyToRun`,
  `PublishReadyToRunComposite`, and `PublishProtocol`.
- `ArtifactsPathLocationType`: `ExplicitlySpecified`, `DirectoryBuildPropsFolder`,
  `ProjectFolder`, `FileBasedApp`, or the empty-value sentinel. See the
  [artifacts path properties](../../src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.DefaultArtifactsPath.props).
- `Configuration`: Hashed build configuration.

#### `taskBaseCatchException`

[`TaskBase`](../../src/Tasks/Common/TaskBase.cs) reports unexpected exceptions from
SDK tasks that inherit it. It excludes handled `BuildErrorException` failures.
`exceptionType` is the exception type. `detail` contains types and stack traces
without exception messages. Neither property is hashed.

#### `PublishProperties`

The [publish target](../../src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.Publish.targets)
reports `PublishReadyToRun`, `PublishTrimmed`, `PublishSingleFile`, `PublishAot`,
and `PublishProtocol`.

#### `WorkloadPublishProperties`

The [workload telemetry target](../../src/Workloads/Manifests/Microsoft.NET.Workload.Mono.Toolchain.Current.Manifest/WorkloadTelemetry.targets)
reports these properties after publishing for a current framework when the Mono
workload targets mobile: `TargetPlatformIdentifier`, `RuntimeIdentifier`, `BlazorWasm`,
`WasmSDK`, `UsingBrowserRuntimeWorkload`, `UsesMaui`, `UsesMobileSDKOnly`,
`UsesOtherMobileSDK`, `MonoAOT`, `NativeAOT`, `Interp`, `LibraryMode`,
`ResolvedRuntimePack` (runtime pack version), and `StripILAfterAOT`.

#### `ReadyToRun`

The [ReadyToRun compilation target](../../src/Tasks/Microsoft.NET.Build.Tasks/targets/Microsoft.NET.CrossGen.targets)
reports `PublishReadyToRunUseCrossgen2`, `PublishReadyToRunContainerFormat`,
`Crossgen2PackVersion` (resolved package version), `CompileListCount` (compile list
item count), and `FailedCount` (compilation failure count).

### MSBuild Engine Telemetry

MSBuild owns these payloads. The SDK logger adds `msbuild/` to their names, hashes
the fields noted below, and aggregates the three task count events. See also
the [MSBuild telemetry guide](https://github.com/dotnet/msbuild/blob/main/documentation/wiki/CollectedTelemetry.md).

#### `msbuild/build`

[MSBuild's build summary][msbuild-build] reports the following fields when available:

- Engine and host: `BuildEngineVersion`, `BuildEngineDisplayVersion`,
  `BuildEngineFrameworkName`, `BuildEngineHost`, `TelemetrySchemaVersion`, `IsCI`,
  and `IsStandaloneExecution`.
- Invocation: `ProjectPath` (the SDK hashes the filename that MSBuild supplies),
  `BuildTarget` (the SDK hashes the target value that MSBuild sanitizes), and
  `ResponseFileUsed`.
- Server and modes: `InitialMSBuildServerState`, `ServerEnableReason`,
  `ServerFallbackReason`, `BuildCheckEnabled`, `MultiThreadedModeEnabled`,
  `TaskHostConsoleOutputForwarded`, and `SACEnabled` (Windows Smart App Control).
- Timings: `BuildDurationInMilliseconds` (from the request),
  `InnerBuildDurationInMilliseconds` (from the engine's start), and
  `CoordinatorWaitDurationMs`.
- Outcome: `BuildSuccess`, `FailureCategory` (primary error category), and
  `ErrorCounts` (string representation of MSBuild's per-category count record,
  not a JSON object).

#### `msbuild/loggingConfiguration`

[MSBuild's logging configuration][msbuild-logging] reports `TerminalLogger`,
`ConsoleLogger`, `FileLogger`, `BinaryLogger`, and `BinaryLoggerUsedDefaultName`
as Boolean strings. When available, it adds `TerminalLoggerUserIntent`,
`TerminalLoggerUserIntentSource`, `TerminalLoggerDefault`, `TerminalLoggerDefaultSource`,
`ConsoleLoggerVerbosity`, and `FileLoggerVerbosity`.

#### BuildCheck events

[MSBuild's BuildCheck telemetry][msbuild-buildcheck] uses `SubmissionId` to
correlate these events:

| Event | When emitted | Additional properties |
| --- | --- | --- |
| `msbuild/buildcheck/acquisitionfailure` | A custom check assembly fails to load. | `AssemblyName`, `ExceptionType`, `ExceptionMessage` (the last two only when available). The SDK hashes all three. MSBuild also truncates and hashes the message before the SDK receives it. |
| `msbuild/buildcheck/run` | BuildCheck run summary. | `RulesCount`, `CustomRulesCount`, `ViolationsCount`, `TotalRuntimeInMilliseconds`. |
| `msbuild/buildcheck/rule` | Rule statistics for a BuildCheck run. | `RuleId` and `CheckFriendlyName` (hashed), `IsBuiltIn`, `DefaultSeverityId`, `DefaultSeverity`, `EnabledProjectsCount`, `ExplicitSeverities` and `ExplicitSeveritiesIds` (comma-separated, when any exist), `ViolationMessagesCount`, `ViolationWarningsCount`, `ViolationErrorsCount`, `IsThrottled`, `TotalRuntimeInMilliseconds`. |

#### Task execution events

The SDK sums integer values from [MSBuild's project telemetry][msbuild-project]
per property across the build. It emits each aggregate at `BuildFinished` only
if it received that event. MSBuild omits zero counts.

| Event | Properties |
| --- | --- |
| `msbuild/build/tasks` | `TasksExecutedCount`, `TaskHostTasksExecutedCount`. |
| `msbuild/build/tasks/taskfactory` | `AssemblyTaskFactoryTasksExecutedCount`, `IntrinsicTaskFactoryTasksExecutedCount`, `CodeTaskFactoryTasksExecutedCount`, `RoslynCodeTaskFactoryTasksExecutedCount`, `XamlTaskFactoryTasksExecutedCount`, `CustomTaskFactoryTasksExecutedCount`. |
| `msbuild/build/tasks/msbuild-subclassed` | One dynamic key per Microsoft task base type used by a custom subclass. MSBuild replaces dots in the base type name with underscores. The value is the usage count. |

The SDK forwards `msbuild/build/tasks/details` without its own aggregation.
When task execution details are available, [MSBuild][msbuild-task-details]
reports `BuildInsightsSchemaVersion`, `TaskCount`
(entries included), `TotalTaskCount` (entries before truncation), and `Tasks`.
`Tasks` is a JSON string with up to 100 entries, ordered by descending execution
count. Each entry supplies `Name`, `TotalMilliseconds`, `ExecutionsCount`,
`IsCustom`, and `IsNuget`. It can also supply `TotalMemoryBytes`, `FactoryName`,
and `TaskHostRuntime`. MSBuild hashes custom task names and unrecognized factory names
from their original UTF-8 bytes, without case normalization, and emits lowercase hex.

<!-- These producer links point to the dependency revision used to verify the schema. -->
[msbuild-build]: https://github.com/dotnet/dotnet/blob/2bef9ab3a91a1c959dd5a6509cabab0a98abfeca/src/msbuild/src/Framework/Telemetry/BuildTelemetry.cs
[msbuild-logging]: https://github.com/dotnet/dotnet/blob/2bef9ab3a91a1c959dd5a6509cabab0a98abfeca/src/msbuild/src/Framework/Telemetry/LoggingConfigurationTelemetry.cs
[msbuild-buildcheck]: https://github.com/dotnet/dotnet/blob/2bef9ab3a91a1c959dd5a6509cabab0a98abfeca/src/msbuild/src/Framework/Telemetry/BuildCheckTelemetry.cs
[msbuild-project]: https://github.com/dotnet/dotnet/blob/2bef9ab3a91a1c959dd5a6509cabab0a98abfeca/src/msbuild/src/Build/BackEnd/Components/Logging/ProjectTelemetry.cs
[msbuild-task-details]: https://github.com/dotnet/dotnet/blob/2bef9ab3a91a1c959dd5a6509cabab0a98abfeca/src/msbuild/src/Build/TelemetryInfra/TasksDetailsTelemetry.cs

### Container Events

#### `sdk/container/inference`

The [base-image task](../../src/Containers/Microsoft.NET.Build.Containers/Tasks/ComputeDotnetBaseImageAndTag.cs)
reports an inferred image or a supplied image that skips inference:

- `InferencePerformed`: `True` if the task inferred the image, otherwise `False`.
- `TargetFramework`: Target framework version as `major.minor`.
- `BaseImage`, `BaseImageTag`, `ContainerFamily`: Only for inferred images or parsed
  user-supplied Microsoft Container Registry images, when available.
- `ProjectType`: `AspNetCore` or `Console`.
- `PublishMode`: `FrameworkDependent`, `SelfContained`, `Trimmed`, or `Aot`.
- `IsInvariant`: Whether the build uses invariant globalization.
- `TargetRuntimes`: Target runtime identifiers separated by semicolons.

#### `sdk/container/publish/success`

The [image publisher](../../src/Containers/Microsoft.NET.Build.Containers/ImagePublisher.cs)
reports this event after a successful local or remote publish. The
[publish context](../../src/Containers/Microsoft.NET.Build.Containers/Telemetry.cs)
defines these properties:

- `RemotePullType`, `RemotePushType`: Registry category, if applicable. Values:
  `Azure`, `AWS`, `Google`, `GitHub`, `DockerHub`, `MCR`, or `Other`.
- `LocalPushType`: Local storage category, if applicable. Values: `Docker`, `Podman`,
  `Wslc`, `MacOSContainer`, `Tarball`, or `Unknown`.
- `LocalPullType`: Reserved for local pull. The SDK does not currently populate it.

#### `sdk/container/publish/error`

Selected base-image retrieval and local publish failures report the same context
as success plus an `error` code. Values: `unknown_repository`, `credential_failure`,
`rid_mismatch`, `missing_binary`, or `local_load`. `credential_failure` adds
`direction` (currently `pull`). `rid_mismatch` adds `target_rid` and `available_rids`
(a comma-separated list).

### `dotnet new` Command MSBuild Evaluation

#### `new/msbuild-eval`

The [`dotnet new` MSBuild evaluator](../../src/Cli/dotnet/Commands/New/MSBuildEvaluation/MSBuildEvaluator.cs)
reports this event after attempting to evaluate a selected project. It does not
report it when project discovery finds zero or multiple candidates.

- `ProjectPath`: Hashed project path.
- `SdkStyleProject`: `True` if the evaluated project uses the .NET SDK, otherwise `False`.
- `Status`: Evaluation status, such as `Succeeded`, `NoRestore`, or `Failed`.
  If the evaluator has no result, it reports `<null>`.
- `TargetFrameworks`: One hashed framework or a comma-separated list of individual
  hashes. If there is no framework value, it reports `<null>`.

## How to update this document

Update this inventory when you add, remove, or change an event, span, or metric.
Record the exact name, trigger, keys, value types, and units. Identify optional
fields and any hashing, redaction, or aggregation. Link to the emitter and, for
forwarded events, check both the dependency's producer and the SDK logger.
