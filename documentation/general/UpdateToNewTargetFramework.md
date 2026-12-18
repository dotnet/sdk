# Updating the SDK to a new target framework

This guide describes the annual rollover where the `main` branch moves from target
framework `net(N-1).0` to `netN.0`. Use a tracking issue for release-specific state,
owners, exact preview versions, and temporary workarounds. Keep this document focused on
the repeatable process and invariants.

Current example: [net12 transition tracking](https://github.com/dotnet/sdk/issues/55851).

## Recommended sequence

The work spans several repositories and should be coordinated in roughly this order.
Some steps can overlap, but the dependency and bootstrap steps must be ordered so the SDK
can build itself throughout the transition.

### 1. Prepare branches and branding

- Update the download/build table for the new `main` and the release candidate branches.
- Update branding so the release branches retain the intended `N-1` branding and `main`
  becomes `N.0.1xx-alpha`.
- Create the next `N-1` feature-band branch and configure the required inter-branch
  flows.
- Move localization after the appropriate release candidate snap.

Branding is best changed in the VMR so product repositories receive a consistent update.
Expect to fix or temporarily disable tests when the branding change flows back.

### 2. Add known framework references

Add the `netN.0` targeting contract in
[`GenerateBundledVersions.targets`](../../src/Layout/redist/targets/GenerateBundledVersions.targets)
before netN runtime packs are available. The live `netN.0` entries can initially resolve
to the current `N-1` product packs; they will move to netN packs when those dependencies
flow.

This change has two equally important parts:

1. Add complete live metadata for `netN.0`.
2. Freeze `net(N-1).0` so later netN package and RID changes cannot alter it.

#### Snapshot the previous TFM's package versions

Capture the exact flowed `N-1` runtime and targeting pack versions for:

- `Microsoft.NETCore.App`
- `Microsoft.WindowsDesktop.App`
- `Microsoft.AspNetCore.App`

Define version-specific properties for those values. While `N-1` is prerelease, use the
exact available package versions. After `N-1` releases, replace temporary pins with
`(N-1).0.$(VersionFeature...)` for the packs published at that version. Keep
`DefaultRuntimeFrameworkVersion` at the GA version, `(N-1).0.0`, so framework-dependent
apps can still run on systems without the latest servicing release.

If the corresponding `VersionFeature...` property does not exist in
[`eng/Versions.props`](../../eng/Versions.props), add it as part of this post-release
cutover, not at branch creation. Set it to the latest published runtime patch number
(`0` at GA, or the released servicing patch if the cutover happens later). Monthly
release-day updates maintain this property afterward. Confirm the exact pack versions
are available on the configured feeds, and update downlevel test targeting packs and
restore-toolset runtime versions together so offline tests use the advertised versions.
When staging those servicing packs, have the
[test SDK overlay](../../src/Layout/redist/targets/OverlaySdkOnLKG.targets) preserve
the generated metadata for that TFM rather than replacing it with bootstrap versions.
Keep a separate Mono runtime pack pin in
[`eng/ManualVersions.props`](../../eng/ManualVersions.props) if the GA or servicing packs
are missing for RIDs supported by the previous pin. This bundled metadata pin is
independent of the workload manifest version.
Keep source-build overrides until the matching stable targeting packs are available
in source-build reference packages (SBRP).

While `N-1` is still the current TFM, keep its generated metadata aligned with the live
packs bundled in the SDK. Activate the frozen values only after the netN targeting packs
become current; otherwise the SDK advertises pack versions that are not installed and
isolated-source restores fail.

Do not leave the previous TFM bound to live `Microsoft*PackageVersion` properties. Those
properties will advance to netN when new dependencies flow.

#### Establish per-TFM RID boundaries

Create explicit `NetN*` item layers for every version-sensitive pack family, even when a
new layer initially inherits `Net(N-1)*` without adding RIDs:

- apphost packs
- CoreCLR runtime packs
- Mono runtime packs, when produced for the new TFM
- Crossgen2 packs, including portable RIDs
- ILCompiler packs, including portable RIDs
- NativeAOT runtime packs
- ASP.NET Core runtime packs

Point aggregate "current" aliases at the new `NetN*` layers. Point the previous TFM's
metadata directly at `Net(N-1)*` layers.

Add new RIDs only when the producing runtime/assets support them. New netN-only RIDs
belong in the `NetN*` layer so older TFMs do not gain unsupported packs. Shared,
non-versioned lists such as WindowsDesktop should remain shared unless the producing
repository introduces a TFM-specific difference.

#### Add the complete live TFM block

Copy the previous live TFM block and audit every copied major number, property, item
name, default version, and RID list. A complete block currently includes:

- `KnownFrameworkReference`
- `KnownAppHostPack`
- `KnownCrossgen2Pack`
- `KnownILCompilerPack`
- NativeAOT `KnownRuntimePack` entries, and Mono entries when produced for the
  new TFM
- `KnownILLinkPack`
- `KnownWebAssemblySdkPack`
- `KnownAspNetCorePack`
- WindowsDesktop, WPF, Windows Forms, and ASP.NET Core framework references

The new TFM uses live product package properties and aggregate current RID lists. The
previous TFM uses frozen package properties and version-specific RID lists.

Preserve intentional cross-TFM conventions only after checking the surrounding entries.
For example, older `KnownWebAssemblySdkPack` entries currently use the current runtime
package version rather than a per-TFM frozen property.

#### Validate the generated contract

Generate `Microsoft.NETCoreSdk.BundledVersions.props` through the normal layout target
and inspect the expanded output, not only the source target.

Verify that:

- one complete entry set exists for `netN.0`;
- netN uses current package properties and current RID aliases;
- `net(N-1).0` uses only frozen `N-1` versions and RID snapshots;
- changing a netN-only RID list does not change generated `net(N-1).0` metadata;
- generated `net(N-2).0` metadata is unchanged; and
- the dynamically generated bundled/current TFM still comes from the current targeting
  pack's `FrameworkList.xml`.

Run the focused framework-reference, default-runtime-version, and self-contained
runtime-pack tests that consume the built bundled versions props.

### 3. Retarget sources independently of the bootstrap SDK

Arcade can build sources targeting `netN.0` with a stage-0 SDK that supports only
`net(N-1).0`. Its `TargetingPacks.BeforeCommonTargets.targets` copies known pack metadata
from a supported baseline and changes the `TargetFramework` metadata. Configure this
after the Arcade props import in [`Directory.Build.props`](../../Directory.Build.props):

- If Arcade has not yet advanced, set `NetCurrent` to `netN.0`; keep
  `SdkTargetFramework` derived from it.
- Explicitly set `TargetingPackBaselineTargetFramework` to the supported `net(N-1).0`;
  do not assume Arcade's default baseline is the previous major version.
- Set `TargetingPackCurrentTargetFramework` to `$(SdkTargetFramework)`. These explicit
  properties also allow targeting independently of Arcade's `NetCurrent` default.
- Raise the repository build's `NETCoreAppMaximumVersion` for the new source TFM.

Keep both `sdk.version` and `tools.dotnet` in `global.json` unchanged for this step.
This changes the source TFM, not the reference-pack API surface or the runtime used to
execute the resulting tools. Inspect the copied versions and generated runtimeconfig
files, then build with the exact pinned stage-0 SDK.

Check the pinned Arcade implementation's coverage. If it does not synthesize an
ASP.NET Core entry, SDK sources that reference ASP.NET Core need a conditional baseline
copy while stage 0 lacks the new entry. An older bootstrap can also lack pruning data
for the new TFM. Scope
`LoadPrunePackageDataFromNearestFramework` to the new source framework (including
platform-qualified variants) and the older bootstrap, and remove it after the bootstrap
update. Use the baseline data instead of allowing missing data and leaving normally
pruned packages in the dependency graph.

Preserve the live reference-pack overrides for the baseline framework, not just packages
whose major version matches the new source TFM. Otherwise compilation uses the older
bootstrap reference pack while the layout ships newer runtime packages. This can leave
framework assemblies copied beside SDK tools. For example, an SDK-local dependency
injection abstractions assembly can load into MSBuild's logger context while options
loads from the shared runtime, causing incompatible `IServiceCollection` type identities.
Check package conflict resolution and the final layout as well as restore.

Update task/tool lookup paths and TFM-specific API baselines with the source outputs.
Keep paths into externally produced packages, such as F# and WindowsDesktop, on their
actual packaged TFM until those producers retarget. Distinguish the compiled SDK TFM
from generated test-app defaults in
[`ToolsetInfo.cs`](../../test/Microsoft.NET.TestFramework/ToolsetInfo.cs).

Also preserve compatibility for SDK packages consumed by other repositories during
stage-2 source-build. For example,
[`WorkloadManifestReader`](../../src/Resolvers/Microsoft.NET.Sdk.WorkloadManifestReader/Microsoft.NET.Sdk.WorkloadManifestReader.csproj)
temporarily includes a previous-TFM target in source-only builds so Arcade's workload
tasks can consume the newly source-built package before Arcade retargets. Validate both
the online build and the offline rebuild using its outputs; the online build alone can
hide this mismatch by consuming older, previously-source-built packages.

### 4. Flow product dependencies and update the bootstrap SDK

- Flow netN runtime, WindowsDesktop, and ASP.NET Core dependencies.
- Update `global.json` separately to a bootstrap SDK build that supports targeting netN.
- Update restore-toolset inputs for the `N-1` runtime where required.

Do not hand-edit generated dependency-flow properties. Follow the repository's
dependency-flow process so versions, manifests, and feeds remain consistent.

### 5. Advance product defaults, tests, and templates

- Confirm SDK sources and all task/tool lookup paths target `netN.0`.
- Update the shared test framework constants in
  [`ToolsetInfo.cs`](../../test/Microsoft.NET.TestFramework/ToolsetInfo.cs).
- Retarget default templates to `netN.0`.
- Update build-time analyzer and package-generation commands that explicitly select the
  current TFM.
- Author workload manifests for the new TFM:
  - Move the Mono toolchain and Emscripten `.Current` workload manifests to `netN`.
  - Create `net(N-1)` Mono toolchain and Emscripten manifest snapshots from the
    `.Current` manifests, not from the older versioned manifests, so net(N-1) keeps any
    changes made while it was current.
  - Register the new versioned manifests in
    [`BundledManifests.targets`](../../src/Layout/redist/targets/BundledManifests.targets).
  - Update Visual Studio workload component resources in
    [`workloads.csproj`](../../src/Workloads/VSInsertion/workloads.csproj): update the
    `.Current` workload branding to netN and add net(N-1) runtime and Emscripten component
    entries.
  - Centralize the previous TFM's workload pack versions through its
    `VersionFeature...ForWorkloads` property in [`eng/Versions.props`](../../eng/Versions.props).
    Use that property in both versioned manifest projects and the `.Current` manifest's
    previous-TFM runtime version entry. If net(N-1) is still prerelease, temporarily pin
    the property to the suffix of the exact flowed version (for example,
    `0-rc.1.26453.118` for `11.0.0-rc.1.26453.118`). After GA, reference the corresponding
    `VersionFeature...` servicing property instead once all required Mono and Emscripten
    packs are published at that version. Runtime GA alone does not establish workload
    pack availability; retain the separate workload pin if required packs are missing.
    Keep the previous TFM independent of live netN dependency versions.

Explicitly pin tests that must temporarily remain on `N-1`, and mark temporary
transition changes with `NetTFMUpdate` so they can be found and removed later.

Templates from other repositories, such as WindowsDesktop templates, may need to remain
pinned to `N-1` until their netN packages are available.
If the bundled SDK still supports only `N-1`, also keep the bundled web/MCP templates
and test-app ASP.NET package references on `N-1`: netN templates generate projects
that the bundled SDK cannot build, and netN ASP.NET packages may no longer support
net(N-1) test apps. Keep the temporary versions in `eng/ManualVersions.props` rather
than changing Maestro-generated dependency versions, and advance them together once
the SDK supports targeting netN. The Windows SDK bundle must also select the template
MSI for `TemplateFrameworkVersion`, which can differ from the SDK's product version
during this transition. Keep the shared MSI filename aligned for the SDK bundle and
Visual Studio redist package ([`GenerateMSIs.targets`](../../src/Layout/redist/targets/GenerateMSIs.targets),
[`VS.Redist.Common.NetCore.Templates.proj`](../../src/Layout/VS.Redist.Common.NetCore.Templates/VS.Redist.Common.NetCore.Templates.proj)).

Default-template tests should compare against `ToolsetInfo.CurrentTargetFramework`,
not the newest installed runtime, which can already be netN during this transition
(see [`ProjectBuildTests`](../../test/EndToEnd.Tests/ProjectBuildTests.cs)).

### 6. Unwind temporary transition changes

- Re-enable or unpin tests and templates disabled during branding and runtime flow.
- Review temporary `NetTFMUpdate` changes and remove those whose prerequisites are met.
- Remove temporary previous-TFM pins that are no longer necessary.
- Replace exact `N-1` framework-pack pins after GA once the required stable packs are published.
- Remove the `NetCurrent` override after the consumed Arcade SDK defines the new
  TFM, and remove temporary `N-1` live-pack assignments after netN packs flow.
  Keep source-build overrides until their separate prerequisites are met.
- Confirm the SDK, tests, templates, and documentation all describe netN as current.

## Common failure modes

- **Backward version leakage:** the previous TFM still references live current-product
  package properties and starts resolving netN packs after dependency flow.
- **Backward RID leakage:** the previous TFM references aggregate current RID lists and
  silently gains netN-only platforms.
- **Partial pack coverage:** only framework references are copied, omitting apphost,
  Crossgen2, NativeAOT, applicable Mono, ILLink, WebAssembly, or internal ASP.NET Core
  metadata.
- **Copy/paste major mismatch:** comments, property names, or item names still identify
  the wrong TFM.
- **Premature hardcoding:** the current or maximum TFM is hardcoded instead of being read
  from the current targeting pack.
- **Untracked temporary changes:** disabled tests and pinned templates are not marked for
  cleanup.

## Historical examples

### net11

- [Transition tracker](https://github.com/dotnet/sdk/issues/50295)
- [Branding](https://github.com/dotnet/sdk/pull/50468)
- [Initial known framework references](https://github.com/dotnet/sdk/pull/50329)
- [CoreCLR Apple mobile RID separation](https://github.com/dotnet/sdk/pull/51429)
- [Additional next-TFM RID metadata](https://github.com/dotnet/sdk/pull/51855)
- [Update frozen net10 versions after release](https://github.com/dotnet/sdk/pull/51925)
- [Backflow from the VMR](https://github.com/dotnet/sdk/pull/52242)
- [Unwind temporary test changes](https://github.com/dotnet/sdk/pull/52512)

### net7

These older changes predate the current VMR and repository layout, but remain useful for
identifying less common transition surfaces:

- [SDK branding](https://github.com/dotnet/sdk/pull/20212)
- [Runtime flow and Blazor baselines](https://github.com/dotnet/sdk/pull/20859)
- [Feeds and runtime flow](https://github.com/dotnet/sdk/pull/19824)
- [Template package updates](https://github.com/dotnet/sdk/pull/27486)
- [Installer known framework references and bootstrap updates](https://github.com/dotnet/installer/pull/11750)
- [Post-release installer template update](https://github.com/dotnet/installer/pull/14961)
