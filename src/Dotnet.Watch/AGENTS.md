# dotnet watch Agent Instructions

Guidance for changes under `src/Dotnet.Watch` (the `dotnet watch` tool and Hot
Reload).

## Where things live

| Path | Role |
|---------|------|
| `dotnet-watch` | The tool executable and CLI surface. Its command/options are defined in `CommandLine/DotnetWatchCommandDefinition.cs`. |
| `Watch` (`Microsoft.DotNet.HotReload.Watch`) | Core watcher library: file-set computation, process launching, Hot Reload, app models. |
| `DotNetWatchTasks` | MSBuild task bundled into the tool for design-time file collection. |
| `DotNetDeltaApplier`, `Web.Middleware`, `BrowserRefresh` | Assemblies injected into compatible app models through the hosting-startup path. |
| `HotReloadAgent.*`, `HotReloadClient`, `AspireService` | Shared code consumed via `.projitems`.|

## Conventions & gotchas

- **Keep console UI out of the `Watch` library.** Only the `dotnet-watch` tool references
  `Spectre.Console`. The `Watch` library also runs headless, for example from Aspire
  ([#53540](https://github.com/dotnet/sdk/pull/53540)).
- **File-based defaults are not the watch tool's runtime framework.** The CLI and
  watch source-link [`FileBasedProgramDefaults`](../Common/FileBasedProgramDefaults.cs).
  Keep [`ProjectGraphFactory`](Watch/Build/ProjectGraphFactory.cs) aligned with
  [`Product.TargetFrameworkVersion`](../Cli/Microsoft.DotNet.Cli.CoreUtils/Product.cs)
  so Hot Reload evaluates the same references that `dotnet build` compiled.
- **Targeted Windows cancellation uses Ctrl+Break.**
  [`ProcessUtilities`](Watch/Utilities/ProcessUtilities.cs) requires a positive process-group ID.
  [Windows does not deliver Ctrl+C to a specified process group](https://learn.microsoft.com/windows/console/generateconsolectrlevent),
  even when the native call reports success. Never broadcast a console signal to group zero.
- **Shared source via `.projitems`.** Several folders share code through
  `*.projitems` imported into multiple projects (not NuGet packages). Before
  refactoring shared files, check every importer.
- **`Watch/RuntimeDependencies.props` controls tool output layout** (the
  `hotreload/<tfm>/…` paths). It must stay in sync with `GetStartupHookPath` in
  `Watch/AppModels/HotReloadAppModel.cs` — a mismatch makes the agent silently fail
  to load and breaks tests.
- **Hot Reload protocol differs per app model.** .NET Core apps use a binary
  named-pipe protocol; Blazor WASM uses JSON over WebSocket. Each protocol has its
  own `HotReloadClient` subclass (e.g. `DefaultHotReloadClient`,
  `WebAssemblyHotReloadClient`); a new app model may need its own implementation.
- **The browser-tools provider owns the browser protocol and replay
  state.** Its fixed `/_framework/dotnet-browser-tools` endpoints live under
  [`HotReloadClient/Web`](HotReloadClient/Web) and are reduced to `connect` (WebSocket)
  and `clear-cache`; the provider serves no settings response or
  JavaScript, no session descriptor, no protocol version, and no HTTP replay. Most
  application hosts reach it through the
  shared-framework-only [`BrowserToolsForwarder`](Web.Middleware/BrowserToolsForwarder.cs)
  installed by the hosting-startup path. Standalone Blazor WebAssembly is the exception:
  it is served by the Blazor Gateway, a separate YARP host that does not activate ASP.NET
  Core hosting startups, so
  [`BrowserRefreshServer`](HotReloadClient/Web/BrowserRefreshServer.cs) configures
  gateway reverse-proxy routes for only `/connect` and `/clear-cache` through `ReverseProxy__*`
  environment variables instead. Never proxy settings to the provider. Keep
  destinations fixed to the trusted loopback provider address, the route root-relative, and
  the encrypted shared-secret WebSocket subprotocol intact. Do not add YARP to arbitrary
  applications.
- **The browser authenticates the provider, so the provider must not serve code.** The
  *build* owns the browser-tools RSA keypair:
  [`EnsureHotReloadBrowserToolsKey`](../StaticWebAssetsSdk/Tasks/EnsureHotReloadBrowserToolsKey.cs)
  writes both halves to deterministic paths under the browser-facing project's intermediate
  output, and
  only the public half is pinned into an application-hosted configuration module. There is
  no watch-to-MSBuild property flow: `dotnet watch` reads the private half back through
  [`SharedSecretBuildOutputs`](HotReloadClient/Web/SharedSecretBuildOutputs.cs) when each browser
  connects. This lets the per-project provider bind before `dotnet run` builds the
  application, avoids a separate watcher build, and observes key rotation after `Clean`.
  The provider validates and imports the current matching pair only long enough to decrypt
  that connection's credential, so a provider can never supply the key that authenticates
  it. The existing `EnableHotReloadInRuntimeConfigDevFile` SDK property controls whether
  the build generates the browser-tools assets and defaults to `true` for Debug builds.
  When present, the initializer fetches the build-owned
  `/_framework/dotnet-browser-tools/hot-reload-settings.json` static web asset and starts
  the client only for `{ "hotReload": true }`. A normal build writes `false` under
  `obj/<configuration>/<tfm>/HotReload/`; after the build and before launching the app,
  watch changes it to `true` only if the bytes differ. Watch also restores `true` after a
  successful in-process rebuild that leaves the application running, and resets it to
  `false` on graceful shutdown or when launch fails to produce a tracked process, so
  a subsequent run without building does not activate a missing provider. Watch does
  not treat changes to this generated file as application edits. The response is non-executable,
  contains no key material, is uncompressed, and requests `Cache-Control: no-store`.
  A build-owned marker written after the disabled settings is paired with the
  settings file in the fast up-to-date check: a watch write makes the settings
  newer than the marker so an ordinary Visual Studio build runs and resets it.
  The initializer's `fetch` uses both `cache: 'no-store'` and a fresh random
  `If-None-Match` validator on every request.
  It takes precedence over ASP.NET Core's older disabled fallback; removing that fallback
  belongs to dotnet/aspnetcore, not this repository. Hosted
  WebAssembly uses the client as the browser-tools project even though the server remains
  the launching project.
  [`BrowserToolsSettings`](HotReloadClient/Web/BrowserToolsSettings.cs) provides
  write-if-different enable/disable operations in the Hot Reload client source imported
  by Watch and Visual Studio. Watch selects eligible projects through
  [`BrowserToolsSettingsExtensions`](Watch/Browser/BrowserToolsSettingsExtensions.cs)
  and calls the helper at launch/rebuild and shutdown. Visual Studio must call the
  helper at its own Hot Reload session boundaries to activate browser tools; simply
  importing the source does not change its session lifecycle. The shared key reader
  does not own mutable settings.
  Watch reads the evaluated `HotReloadBrowserToolsEnabled` property to discover whether
  that project produces browser keys; it does not reconstruct the build's enablement
  condition from individual properties.
  See
  [`Microsoft.NET.Sdk.StaticWebAssets.HotReload.targets`](../StaticWebAssetsSdk/Targets/Microsoft.NET.Sdk.StaticWebAssets.HotReload.targets).
  Never move executable browser-tools code back into the provider, never let the private
  key or the browser's shared secret reach a build property, an application asset or a log,
  and keep the generated assets build only.
- **Replay lives in the WebSocket handshake.** The provider sends the current snapshot as
  the first message on an accepted connection and releases live messages for that
  connection only after the browser acknowledges it, so there is no wire-level generation
  id. The internal epoch in
  [`BrowserRefreshServer`](HotReloadClient/Web/BrowserRefreshServer.cs)
  exists only to drop work produced by a superseded client; do not surface it on the wire.
- **Activation is app-model-specific, but the browser client is shared.** MVC and Razor
  Pages use
  [`BrowserRefreshTagHelperComponent`](Web.Middleware/BrowserRefreshTagHelperComponent.cs)
  through the built-in body TagHelper; it never runs for `.razor` root components, so
  Blazor apps rendered on the server rely on the Web SDK's build-only `afterWebStarted`
  initializer instead. Standalone and hosted Blazor WASM use a build-only watch activation
  initializer added by the WASM SDK for every supported target
  framework; from `onRuntimeConfigLoaded` it sets the watch-private activation variable
  `__DOTNET_WATCH_BROWSER_TOOLS` and `DOTNET_MODIFIABLE_ASSEMBLIES`, and from
  `onRuntimeReady` it imports the application-hosted configuration module. In hosted Blazor
  Web apps, the same client-owned initializer also imports the configuration from
  `afterWebStarted`: per-page static SSR must connect to browser tools even when no
  WebAssembly component starts. Keep this Web-start activation independent of the runtime's
  debug gate and preserve the single client-owned keypair. Share the settings request across
  Web-start and runtime callbacks so they agree on activation. Blazor guarantees
  every `onRuntimeConfigLoaded`
  callback runs before any `onRuntimeReady` callback and passes the same config object to
  all initializers, so pass *activation state* between initializer modules through that
  config rather
  than through `globalThis` or a cross-module import: initializer load order is unspecified
  and each module's URL is subject to fingerprinting. Do not use
  `__ASPNETCORE_BROWSER_TOOLS` as that handshake, because .NET 8 interprets it as a request
  to load the removed application-hosted `blazor-hotreload.js`. On .NET 10+ the
  same WebAssembly watch initializer loads the SDK Hot Reload agent assembly and applies managed
  updates; older target frameworks fall back to the runtime's own
  `window.Blazor._internal.applyHotReload`. The configuration module may also be imported
  by a host activation path; duplicate activation is absorbed by module caching and the
  client's injection sentinel.
  Static/custom HTML that has no supported
  initializer requires user-provided activation; do not add build-time `index.html`
  rewriting. Apps that disable `StaticWebAssetsEnabled` or `JSModulesEnabled` cannot host
  the client and therefore cannot receive browser tools.
- **Replay and deferred updates share the Hot Reload agent's `globalThis`
  rendezvous.** The provider sends the replay snapshot exactly once, so applying it before
  the agent is ready would drop those updates while the browser still acknowledged success.
  The WebAssembly watch initializer stores its readiness promise and the SDK agent's apply
  functions on `globalThis.__DOTNET_WATCH_HOT_RELOAD_AGENT`, and
  resolves readiness in a `finally`. For early Web activation, `afterWebStarted` also
  creates `pendingUpdates` synchronously before checking provider settings, unless the
  agent is already ready. The browser
  client retains both replayed and live updates there until runtime readiness, then
  drains them in order at runtime readiness without blocking SSR refresh. Older runtimes
  release readiness from `afterWebAssemblyStarted`, after Blazor configures its interop
  dispatcher; deferred apply failures are reported in
  the browser console. This state cannot use the runtime config object because it must
  exist before WebAssembly starts. Keep the rendezvous helpers in
  the [WebAssembly initializer](../WasmSdk/Sdk/HotReload/Microsoft.NET.Sdk.WebAssembly.HotReload.lib.module.js.template)
  and the Static Web Assets SDK's `HotReload-browser-tools.js` in sync. The wait is
  bounded and best effort for activation paths without a deferred WebAssembly queue, so
  they degrade to a logged warning instead of a reload loop.
- **A started agent that cannot apply an update must fail the acknowledgement.** `dotnet watch`
  treats an acknowledged update as applied, so any path that answers with an empty log is
  indistinguishable from a successful apply and produces "C# and Razor changes applied"
  while nothing changed. Updates received before WebAssembly starts are acknowledged
  only after being retained for deferred application. [`WebAssemblyHotReload`](HotReloadAgent.WebAssembly.Browser/WebAssemblyHotReload.cs)
  therefore records why the agent was not created and throws that reason from
  `ApplyHotReloadDeltas` instead of returning an empty log; the throw surfaces through
  `[JSExport]`, the client reports `success: false`, and
  [`RunningProjectsManager`](Watch/HotReload/RunningProjectsManager.cs) suppresses both the
  applied message and the Aspire notification when any client's apply task failed. Replay is
  the deliberate exception: an apply failure while initializing is logged as an error but
  does not fail initialization, because the provider disposes a connection whose
  initialization reported failure and the client reloads on close, which would loop.
- **.NET 9 WebAssembly is the one target framework that needs
  `__ASPNETCORE_BROWSER_TOOLS`.** Its `WebAssemblyHotReload` creates the Hot Reload agent
  only inside `InitializeAsync`, which the runtime calls only when that variable is set, so
  without it nothing is applied. The
  [initializer template](../WasmSdk/Sdk/HotReload/Microsoft.NET.Sdk.WebAssembly.HotReload.lib.module.js.template)
  therefore has a `__RUNTIME_HOT_RELOAD_AGENT__` placeholder that
  [`Microsoft.NET.Sdk.StaticWebAssets.HotReload.targets`](../StaticWebAssetsSdk/Targets/Microsoft.NET.Sdk.StaticWebAssets.HotReload.targets)
  substitutes with `true` only when `TargetFrameworkVersion` equals `9.0`. .NET 8 must not
  get it (it would import the removed `blazor-hotreload.js`) and .NET 10+ must not get it
  (the SDK ships its own agent). That initialization path also fetches
  `/_framework/blazor-hotreload` for previously applied deltas, so
  [`HostingStartup`](Web.Middleware/HostingStartup.cs) answers that route locally with an
  empty update array: replay belongs to the authenticated WebSocket, and serving deltas over
  an unauthenticated route would be a security regression. The route is not forwarded to the
  provider, and its only consumer is the .NET 9 WebAssembly runtime.
- **The forwarder preserves the provider's pre-upgrade rejection.** The provider answers an
  invalid encrypted subprotocol with a status-only HTTP 400 *before* accepting the
  WebSocket. [`BrowserToolsForwarder`](Web.Middleware/BrowserToolsForwarder.cs) opts into
  `ClientWebSocketOptions.CollectHttpResponseDetails` and, on a failed upgrade, relays
  `ClientWebSocket.HttpStatusCode` only when it is an error status, falling back to 502
  otherwise. The narrowing matters: that property is recorded before the upgrade response is
  validated, so a handshake that failed *after* the provider switched protocols reports 101,
  and relaying it would make the application announce an upgrade it never performed. Both
  members are .NET 7+ while the
  assembly targets `net6.0`, so they are reached through cached reflection. Do not widen this
  into a blanket status mapping and do not swallow genuine transport failures.
- **Browser-tools forwarding must observe application shutdown.**
  [`BrowserToolsForwarder`](Web.Middleware/BrowserToolsForwarder.cs) links
  `RequestAborted` with `IHostApplicationLifetime.ApplicationStopping` for both WebSocket
  pumps. Kestrel waits for upgraded requests during
  graceful shutdown before aborting them, so `RequestAborted` alone can keep the application
  alive past watch's process-cleanup deadline. Expected shutdown cancellation disposes both
  sockets without logging an application error.
- **Server hosting startup is intentionally thin.**
  [`HostingStartup.cs`](Web.Middleware/HostingStartup.cs) registers only the MVC/Razor
  TagHelper component and the reserved forwarder for the modern path. The BrowserRefresh
  assembly still appears in `DOTNET_STARTUP_HOOKS` so the out-of-application hosting
  startup assembly can be resolved, but its
  [`StartupHook`](Web.Middleware/StartupHook.cs) is a no-op. Managed server updates
  continue to use the separate `Microsoft.Extensions.DotNetDeltaApplier` startup hook.
  Do not restore response rewriting, application-hosted browser scripts, or parallel
  legacy endpoints.
- **`CompilationHandler` drives Roslyn** via
  `Microsoft.CodeAnalysis.ExternalAccess.HotReload`; unsupported edits fall
  back to a full rebuild + restart.

## Tests

- `test/dotnet-watch.Tests`. Parallelism is **ClassLevel by design** —
  don't switch to method-level; these are heavy process-spawning tests and it causes
  Helix timeouts.
- `InProcTestWatcher` runs the watcher in-process with a mocked process launcher.
