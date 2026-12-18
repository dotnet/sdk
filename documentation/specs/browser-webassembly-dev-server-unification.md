# Browser WebAssembly dev-server unification (discussion draft)

## Status

Discussion starter only: not a decision, design or rollout plan.
It was split from the review of
[`dotnet test` for browser WebAssembly](dotnet-test-for-browser-webassembly.md)
so that document can stay focused on testing. The tracking issue is
[dotnet/runtime#122144](https://github.com/dotnet/runtime/issues/122144) (open).

Source links are pinned to
dotnet/runtime@`1b57f6049f559c7ab319ddeed7099d85cf3275be`,
dotnet/aspnetcore@`cdb00abe317844642a48f93cbf60b3b2bcf3b3dc`,
dotnet/sdk@`aa736975eb44c7b66ac650cf0afe68a16cd6db2d` and, for the proposed
test gateway, dotnet/sdk@`5b0e5fbe3af389fc93edc920c9982ea0ac2c20c2`.

## Inventory of local HTTP servers

Servers that host browser WebAssembly assets:

| Server | Owner | Selected by | What it does |
| --- | --- | --- | --- |
| WasmAppHost [DevServer][rt-devserver] | dotnet/runtime | `dotnet run` for `Microsoft.NET.Sdk.WebAssembly`, through [`Browser.targets`][rt-run], which passes `--use-staticwebassets` unless another host owns run parameters. | Static Web Assets endpoints, `index.html` fallback, COOP/COEP, and a [`POST /upload/{filename}`][rt-upload] endpoint enabled by `DEVSERVER_UPLOAD_PATH`. Prints [`App url:`][rt-appurl]. |
| WasmAppHost [WebServer][rt-webserver] | dotnet/runtime | WasmAppHost [without `--use-staticwebassets`][rt-select] (the older template path). | Static files from the app directory, optional COOP/COEP, CORS and WebSockets. |
| [Blazor Gateway][gw] | dotnet/aspnetcore | Standalone Blazor WebAssembly apps since [dotnet/aspnetcore#65982](https://github.com/dotnet/aspnetcore/pull/65982) and templates since [dotnet/aspnetcore#66729](https://github.com/dotnet/aspnetcore/pull/66729); its [targets][gw-targets] set `RunCommand` and suppress WasmAppHost. | `MapStaticAssets` plus a YARP reverse proxy for backend calls. |
| [Blazor WebAssembly DevServer][aspnet-devserver] (`blazor-devserver`) | dotnet/aspnetcore | Projects whose [run arguments][aspnet-devserver-run] use it; the previous template default. | `MapStaticAssets`, SPA fallback and COOP/COEP. |

Other local servers that do **not** serve application assets:

| Server | Owner | Role |
| --- | --- | --- |
| [`dotnet watch` browser refresh server][watch] | dotnet/sdk | WebSocket channel for browser refresh and hot reload. |
| [`dotnet test` HTTP gateway][test-gateway] (proposed in [dotnet/sdk#56305](https://github.com/dotnet/sdk/pull/56305)) | dotnet/sdk | Loopback, bearer-authenticated MTP results, control and artifact transfer. The browser test design keeps serving assets in WasmAppHost. |

The browser debug proxy is also a separate process and is not inventoried here.

## Related issues

- [dotnet/runtime#122144](https://github.com/dotnet/runtime/issues/122144)
  (open): unify the WasmAppHost DevServer with the Blazor Gateway.
- [dotnet/aspnetcore#67814](https://github.com/dotnet/aspnetcore/issues/67814)
  (closed as completed, with no closing change linked in its timeline):
  Gateway gaps for COOP/COEP, a `/console` WebSocket and the upload endpoint;
  the debug proxy was out of scope. The pinned Gateway's
  [`BlazorGateway.cs`][gw] and `Program.cs` contain none of these.
  [dotnet/runtime#130764](https://github.com/dotnet/runtime/pull/130764),
  which packed the Gateway into the WebAssembly packages, closed unmerged.
- [dotnet/aspnetcore#67887](https://github.com/dotnet/aspnetcore/issues/67887)
  (open): Gateway reverse-proxy configuration from project config files.
- [dotnet/aspnetcore#67094](https://github.com/dotnet/aspnetcore/issues/67094)
  and [dotnet/aspnetcore#67095](https://github.com/dotnet/aspnetcore/issues/67095)
  (open): a Gateway container image and replacing Aspire's inlined Gateway copy.
- [dotnet/runtime#139420](https://github.com/dotnet/runtime/issues/139420)
  (open, adjacent): browser hot reload for custom `dotnet.js` hosts.

## Scope questions

1. Which hosts converge: the WasmAppHost DevServer only, or also its
   WebServer path and the legacy `blazor-devserver`?
2. Which entry points must use the result: `dotnet run`, Visual Studio F5,
   `dotnet watch`, Aspire, containers, published output?
3. Do WasmAppHost's non-browser hosts (Node.js, V8, WASI) stay in WasmAppHost?
4. Where do test-harness features (`/console`, upload) live, given the goal of
   keeping test infrastructure out of the Gateway? Are they still needed by
   runtime test infrastructure?
5. Is the debug proxy in or out of scope?
6. Should `dotnet test` switch to the unified host later, and under what
   compatibility contract?

## Design questions

1. Which component and package ship the unified host, and how does it stay
   version-aligned with the runtime pack across servicing?
2. What explicit selection contract replaces today's `RunCommand` overrides,
   `_WebAssemblyUserRunParameters` and `blazor-devserver.dll` detection?
3. What machine-readable launch contract (URL, readiness, port zero, exit
   behavior) replaces parsing `App url:` from stdout?
4. Where does COOP/COEP and CORS policy come from: build properties, host
   configuration or both?
5. How are dev- or test-only endpoints added without putting them in the
   Gateway: separate middleware, a separate process, or removal?
6. Which Static Web Assets manifests are inputs for build and publish layouts?
7. How does the host integrate with `dotnet watch` refresh and hot reload?
8. What are the binding, TLS and authentication defaults?

[rt-devserver]: https://github.com/dotnet/runtime/blob/1b57f6049f559c7ab319ddeed7099d85cf3275be/src/wasm/host/DevServer/DevServerStartup.cs#L74-L80
[rt-upload]: https://github.com/dotnet/runtime/blob/1b57f6049f559c7ab319ddeed7099d85cf3275be/src/wasm/host/DevServer/DevServerStartup.cs#L117
[rt-webserver]: https://github.com/dotnet/runtime/blob/1b57f6049f559c7ab319ddeed7099d85cf3275be/src/wasm/host/WebServerStartup.cs#L48-L66
[rt-select]: https://github.com/dotnet/runtime/blob/1b57f6049f559c7ab319ddeed7099d85cf3275be/src/wasm/host/BrowserHost.cs#L85-L97
[rt-appurl]: https://github.com/dotnet/runtime/blob/1b57f6049f559c7ab319ddeed7099d85cf3275be/src/wasm/host/BrowserHost.cs#L80
[rt-run]: https://github.com/dotnet/runtime/blob/1b57f6049f559c7ab319ddeed7099d85cf3275be/src/wasm/packaging/Microsoft.NET.Sdk.WebAssembly.Pack/build/Microsoft.NET.Sdk.WebAssembly.Browser.targets#L29-L40
[gw]: https://github.com/dotnet/aspnetcore/blob/cdb00abe317844642a48f93cbf60b3b2bcf3b3dc/src/Components/Gateway/src/BlazorGateway.cs#L107-L120
[gw-targets]: https://github.com/dotnet/aspnetcore/blob/cdb00abe317844642a48f93cbf60b3b2bcf3b3dc/src/Components/Gateway/src/build/Microsoft.AspNetCore.Components.Gateway.targets#L1-L15
[aspnet-devserver]: https://github.com/dotnet/aspnetcore/blob/cdb00abe317844642a48f93cbf60b3b2bcf3b3dc/src/Components/WebAssembly/DevServer/src/Server/Startup.cs#L69-L119
[aspnet-devserver-run]: https://github.com/dotnet/aspnetcore/blob/cdb00abe317844642a48f93cbf60b3b2bcf3b3dc/src/Components/WebAssembly/DevServer/src/build/Microsoft.AspNetCore.Components.WebAssembly.DevServer.targets#L6
[watch]: https://github.com/dotnet/sdk/blob/aa736975eb44c7b66ac650cf0afe68a16cd6db2d/src/Dotnet.Watch/HotReloadClient/Web/BrowserRefreshServer.cs#L24
[test-gateway]: https://github.com/dotnet/sdk/blob/5b0e5fbe3af389fc93edc920c9982ea0ac2c20c2/src/Cli/dotnet/Commands/Test/MTP/IPC/HttpTestHostGateway.cs#L51-L60
