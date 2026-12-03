# Layout Agent Instructions

Guidance for changes under `src/Layout`.

`src/Layout` **assembles and packages the shippable SDK**. It consumes
already-built components (the CLI, templates, SDKs, workload manifests, runtimes) and
lays them out into the redist directory and OS installers. It rarely implements
product behavior — most changes here are about *what gets bundled* and *how it's
packaged*.

## Where things live

| Path | Role |
|------|------|
| `redist/` | Composes the SDK layout: `redist.csproj` + the `targets/` that copy components into the redist. Also hosts the `dnx` launcher scripts. |
| `pkg/{deb,osx,windows}` | Native OS installer authoring (Debian/RPM, macOS `.pkg`, Windows MSI/bundle inputs). |
| `finalizer/` | Native Windows executable run during MSI/bundle install/uninstall that maintains the SDK installation registry records. |
| `VS.Redist.Common.*` | Visual Studio redist authoring projects — package SDK components for the VS installer. |

### Inside `redist/targets`

Two families of targets:

- **`Bundled*.targets` — *what* ships inside the SDK.** Each
  declares the components to bundle as MSBuild items.
- **`Generate*.targets` — *how* it's laid out and packaged.**

## Conventions & invariants

- **Bundled-component versions flow in from `eng/Version.Details.{xml,props}`**
  (managed by dependency flow / darc). To bundle or bump a component, set its version
  there and reference the generated `$(<Name>PackageVersion)` property from the
  matching `Bundled*.targets` — **never hardcode a version** in a Layout target. (For
  example, a bundled template is a `<BundledTemplate Include="..."
  PackageVersion="$(...)"/>` item whose version is defined in `Version.Details`.)
- Producing the laid-out SDK requires the **full repo build** (so the components exist
  to copy), not just this project — see the root build/dogfood instructions.

Downlevel test runtimes are acquired by
[`eng/restore-toolset.ps1`](../../eng/restore-toolset.ps1) and
[`.sh`](../../eng/restore-toolset.sh) and overlaid by
[`OverlaySdkOnLKG.targets`](redist/targets/OverlaySdkOnLKG.targets).
For stabilized runtimes, the scripts record the build-stamped version in
`.sdk-runtime-build-version` so a stale runtime is replaced when the build changes.
The cross-architecture sidecar overlay excludes current-band .NET and ASP.NET Core
runtimes to avoid overwriting the runtimes staged by the SDK.
Targeting packs required by offline tests belong in that test-only overlay too,
not in `BundledLayoutPackage`. Keep their versions aligned with
`GenerateBundledVersions.targets`.
Windows GUI tests also need the matching Windows Desktop shared runtime.
Workload devserver runtimes follow
[`VersionFeature110ForWorkloads`](../../eng/Versions.props), which can be newer
than the test targeting packs pinned by
[`Net110PackageVersion`](../../eng/ManualVersions.props).

### macOS tool signing

`CreateRoslynAppHosts` (called by `PublishRoslyn`) and `CreateMSBuildAppHost` ad hoc sign the concrete SDK apphosts with
per-tool `SigningIdentifier` metadata and their existing entitlement files, while
preserving other signing metadata. Official signing must preserve those identifiers
and entitlements or explicitly supply the same values. Do not assign a shared
product identifier to apphost templates.
Use `CreateRoslynAppHosts` to regenerate apphosts in an existing SDK layout without
re-copying compiler files from the Roslyn package.
Identifiers use `com.microsoft.dotnet.<executable-name>` in lowercase, including
`msbuild`, `vbcscompiler`, and the `dotnet-*` tool names.

`LayoutBundledTools` ad hoc signs the three native `aspnetcoretools` shims after
copying the selected package into the SDK layout. It preserves existing entitlements,
requirements, signing flags, hardened runtime version, and launch and library
constraints while explicitly setting the identifier, without adding JIT
entitlements to NativeAOT tools. Its file selection is scoped to the selected
package version and RID (`tools/*/<rid>`).
The framework directory is `any` for self-contained tools. Selection excludes
debug-symbol bundles.
This is an integrated signing experiment: permanent signing belongs in the
ASP.NET Core publishing targets so standalone packages have the same identities,
and SDK composition does not replace a producer's official signature.

### SDK staging incrementality

The targets below manage their own incremental state. When you change these targets,
preserve the behavior. Do not create, delete, or publish the state files by hand.

#### Metadata generation

The targets in
[`GenerateBundledVersions.targets`](redist/targets/GenerateBundledVersions.targets)
write a metadata file only when its content changes. The targets still run because they
also initialize properties and items that later targets consume.

#### Runtime identifier chain

`GenerateSdkRuntimeIdentifierChain` writes `NETCoreSdkRuntimeIdentifierChain.txt`. The
file starts with the input runtime identifier (RID), then lists each fallback RID from
`PortableRuntimeIdentifierGraph.json`. In this section, the RID graph means that fallback
data. It does not mean the MSBuild target graph.

The target stores its state under
`$(IntermediateOutputPath)/incremental-layout/sdk-runtime-identifier-chain.*`. The
`.inputs` file records the RID, package mapping, output path, and implementation files.
The `.complete` file records successful processing of those inputs. The target deletes
`.complete` before generation and recreates it after the output exists.

The completion file is separate from the chain file because an update to the RID graph
can produce the same chain content. In that case, the target records processing of the
new graph without changing the chain file. Preserve this sequence when editing the target.
[`SdkMetadataTests`](../../test/sdk-tasks.Tests/SdkMetadataTests.cs) covers this behavior.

#### JSON finalization

The JSON-producing targets read an original source file, apply all changes, and replace
the destination only when the final content differs. Preserve that source-to-final flow.
Do not add a raw copy that can overwrite an SDK file after finalization.

`PublishFSharp` publishes the child project under
`IntermediateOutputPath/fsharp-publish`. The layout targets copy the compiler payload
from that directory and create the final `fsc` and `fsi` `.runtimeconfig.json` and
`.deps.json` files in the SDK.

`RetargetTools` runs as a repair pass without an incremental stamp. It moves legacy
`15.0` files and excludes testhost runtime config files. Other targets can stage files
after an earlier pass, so `RetargetTools` must inspect the layout each time it runs.
[`SdkJsonLayoutTests`](../../test/sdk-tasks.Tests/SdkJsonLayoutTests.cs) covers this behavior.

#### Apphost generation and copy stability

In [`GenerateLayout.targets`](redist/targets/GenerateLayout.targets),
`_GenerateRoslynAppHosts` batches over the `_RoslynAppHost` inventory from
[`Directory.Build.props`](Directory.Build.props) using qualified metadata in target-level
`Inputs`/`Outputs`; `_GenerateMSBuildAppHost` handles MSBuild.
Both make per-host incremental decisions based on the source files' timestamps, including
the template, managed assembly, actual SDK task assembly, and HostModel dependency.
Small per-host fingerprint files capture property and path inputs that MSBuild cannot
compare directly, including managed package identity and per-tool signing identifiers;
macOS inputs also include the applicable entitlements. Do not serialize file timestamps
into these fingerprints.
A changed fingerprint or missing host triggers regeneration (and signing on macOS), while
unchanged inputs preserve the host. The shared preparation target fails when the selected
apphost template is missing. macOS hosts are signed once with final entitlements; the
writer's preliminary ad-hoc signing is disabled. Signing preserves the upstream metadata
and uses each host's `SigningIdentifier`. Signing paths and identifiers are passed through
`Exec`'s task-scoped environment and expanded inside double quotes, rather than interpolated
into shell source, so literal dollar signs and backticks remain part of the values.
A failed generation or signing removes the affected host so the next build repairs it.
`PublishRoslyn` stages compiler files before calling `CreateRoslynAppHosts`. The latter
also works directly on an existing layout without publishing those files or requiring the
Roslyn package; both entry points initialize the package path used in host fingerprints.
`CreateMSBuildAppHost` keeps the optional Windows type-library copy outside the skippable
generation target. Layout copy producers use `SkipUnchangedFiles`, including the Containers imports,
while the Containers child `Publish` still runs. Coverage is in
[`SdkAppHostLayoutTests`](../../test/sdk-tasks.Tests/SdkAppHostLayoutTests.cs); the
entitlements are declared in `test/UnitTests.proj` for Helix.

### Workload manifest layout ownership

[`LayoutManifests`](redist/targets/BundledManifests.targets) may only delete the
workload manifest files it owns; leave all other files in the layout alone. See
[`WorkloadManifestLayout.cs`](../Tasks/sdk-tasks/WorkloadManifestLayout.cs) for
which paths count as owned.
Downloaded package inputs come from NuGet's normalized version directory, but layout
destinations retain the supplied version spelling; the package-path resolver in
[`WorkloadManifestLayout.cs`](../Tasks/sdk-tasks/WorkloadManifestLayout.cs) keeps
these separate.

Test stale-file cleanup by running `LayoutManifests` directly. When
[`LayoutBundledComponents`](redist/targets/GenerateInstallerLayout.targets) uses its
legacy path (see below), a full installer build first deletes the whole destination,
which hides cleanup bugs.

### Bundled component layout ownership

[`LayoutBundledComponents`](redist/targets/GenerateInstallerLayout.targets) uses a
combined input manifest, output inventory, and completion stamp for warm-build
incrementality. Keep stale-output discovery limited to the files it owns: root runtime
files, `host`, `shared`, `packs`, `library-packs`, and files nested under
`sdk/<version>`. Root files directly under `sdk` are not owned. When adding an output
source or destination, update the paired inventories and cover stale, missing, and
unowned files in [`IncrementalLayoutTests`](../../test/sdk-tasks.Tests/IncrementalLayoutTests.cs).

Archive extraction has its own `.archives.inputs` manifest and `.archives.complete`
stamp, so a package or SDK-only change recopies those files without re-extracting
runtime archives. Keep every archive input in both manifests; the combined manifest
decides whether the archive target is reached.

For TAR archives, preparation caches entry names against the compressed content
hash and still checks their destinations against the live filesystem. On an
inventory miss, preparation and extraction share a temporary uncompressed TAR.
Delete it after the layout target; only the entry inventory is reused across builds.

Preparation compares the expected files with a live listing of owned files.
The same check invalidates the combined layout and archive stamps as needed and
provides the stale files to delete. Run full mapping validation only when the
layout needs work, and verify the outputs after writing them. A missing or empty
layout directory can skip the existing-output scan and deletion before
extraction, but it must invalidate both stamps. On that path, the final stamp can
reuse archive verification and the successful copy results when they account for
every copy destination. Otherwise, verify the entire layout before stamping.
Missing state alone does not make a partially populated layout safe for these
shortcuts.

The [bundled SDK copy](redist/targets/GenerateInstallerLayout.targets) reads the redist
project's staging tree. Keep test project outputs out of that tree so test builds
cannot add files to the SDK or invalidate a warm layout.

Structural mapping validation has a separate stamp keyed by the ordered source
and destination lists, not the source timestamps. A copy-only edit can reuse it;
packages named directly rather than discovered by globbing must still be checked
for existence before changing the layout. On Windows, validation can avoid
repeated short-name lookups for normalized destinations under a missing layout
root. Existing roots and source paths still use full path normalization.

The incremental path is disabled when Crossgen, non-Windows runtime-pack symlink
replacement, or installer assembly deduplication runs. These transforms still use the
legacy full-layout cleanup until they can participate in the incremental ownership
model. State files are not deletion authority.

### Workload metadata and root shim ownership

In [`GenerateInstallerLayout.targets`](redist/targets/GenerateInstallerLayout.targets),
`LayoutWorkloadUserLocalMarker` owns only `metadata/workloads/<feature-band>/userlocal`
in the redist staging tree. It removes obsolete markers, including when source-only
mode is disabled, but preserves other workload metadata and files under unrecognized
band directories. Empty recognized band directories can be pruned; shared parent
directories and nonempty bands are not removed.

`LayoutDnxShim` owns only the root `dnx` and `dnx.cmd` staging files.
`LayoutIntermediateDnxShim` owns the same pair in intermediate installer staging,
where neither file is included on Windows/macOS because the sharedhost installer owns
the launcher. Platform selection follows the build host, not the target RID.
[`WorkloadMetadataLayout.cs`](../Tasks/sdk-tasks/WorkloadMetadataLayout.cs) and
[`GetDnxShimLayout.cs`](../Tasks/sdk-tasks/GetDnxShimLayout.cs) constrain
discovery to owned paths.
State files are not deletion authority.
