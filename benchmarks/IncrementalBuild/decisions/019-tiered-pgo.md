# 019: Turn tiered PGO off for CI and one-shot builds

**Decision: set `DOTNET_TieredPGO=0` in CI and other builds that start
fresh processes. Propose it as the default for the SDK's MSBuild
processes only if other machines confirm it.** It needs no code change
and made fresh stock builds 35-38% faster at 50 and 102 projects here.

![Fresh builds at 50 and 102 projects are more than a third shorter with tiered PGO off.](../illustrations/tiering.svg)

## Why it happens

Tiered PGO collects profiles from running code so the JIT can optimize it
better later. That pays off in a long-lived server. A fresh build may end
before it does. Our explanation is that hot precompiled methods are first
replaced by slower instrumented versions, and that the extra JIT work
competes with the build for two CPUs. **We inferred this from the timings
and haven't traced it.**

Nearly all of the gain comes from the MSBuild process. Turning PGO off
only in the compiler server changed little.

## What about reused processes?

We expected a clear penalty once PGO had time to pay back. The evidence
is mixed. In the first two passes, builds 9-19 averaged 27-29% slower
with PGO off. In the next two they were 13% faster and 2% slower. In
**all four passes**, PGO off still had the lower total time after 19
builds. A long enough session could reverse that.

## Rejected

- **Profile in optimized code instead**
  (`TieredPGO_InstrumentedTierAlwaysOptimized`). We hoped it would keep
  both benefits. Fresh builds were as slow as the default.
- **Tune the tier-up delay and call count.** In the cold compiler
  experiment this was no better than turning PGO off.

## Before changing a default

Everything here ran on one 2-CPU Linux machine with small generated
projects. More cores may hide the JIT work. Repeat on 8 or more CPUs, on
Windows and on a real repository. The SDK could then set
`System.Runtime.TieredPGO` in the runtime configuration of its MSBuild
host, with no change to users' applications.

We searched issues and pull requests in the msbuild, sdk, roslyn and
runtime repos and didn't find this reported. The search was short.

[Measurements](../results/README.md#tiered-pgo)
