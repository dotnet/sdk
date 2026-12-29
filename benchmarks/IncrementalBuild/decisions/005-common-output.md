# 005: Request a common SDK output tree

Accepted as a distinct, opt-in file contract, 2026-12-29.

The shared library body edit requires one compiler invocation at every
scale, but the default SDK layout deploys its DLL and PDB to every
consumer. Two independent [OS measurements](../results/README.md#attribution-not-latency)
confirmed 720 renames for 20 changes to one file in the 18-project graph.
At 1,000 projects the driver replaced 2,000 files per edit. Faster hashing
doesn't remove the writes.

Instead of adding a virtual filesystem, issuing hard links, or ignoring
some destinations, ask MSBuild for a different output graph. Its
[copy-local target](https://github.com/dotnet/msbuild/blob/17f1463579326629a145ca2c124b9cb0febe7313/src/Tasks/Microsoft.Common.CurrentVersion.targets)
already supports `UseCommonOutputDirectory`. Pair that with an explicit
absolute `OutDir` under the entry project's watched `bin` directory.
[Capture](../BuildPlan.cs) must confirm the actual target path for every
project. A compiled producer now has one deployment destination. Keep the
separate intermediate and promoted reference assemblies.

Guardrails: use the same [layout options](../Deployment.cs) for the CLI
control and parity rebuild. Verify application behavior, exactly two file
replacements per compiled project and artifact hashes for this layout.
Require unique project names and a single framework; reject unsupported
inputs instead of falling back into a different tree. Do not infer that
this supports arbitrary package assets, plugins, multiple configurations,
or consumers requiring independent output trees. Hard links would couple
in-place writes to ostensibly independent files. Skipping destination hash
checks would weaken validation. Neither is needed for this experiment.
