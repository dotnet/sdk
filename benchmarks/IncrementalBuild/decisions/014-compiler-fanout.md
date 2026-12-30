# 014: Separate compiler dependencies from debug provenance

**Decision: prototype a compiler-owned incremental emit, not a faster
queue of full recompilations.** Keep the experiment in shadow mode:
the ordinary compiler is the oracle on every edit. No installed compiler,
SDK build or FastBuild path uses the prediction.

## Why unchanged code still produced a different DLL

![The selective compiler path relinked all 16 libraries on an unused public addition and rebuilt all 16 on a shared constant.](../illustrations/fanout.svg)

In the [experiment](../results/README.md#compiler-fanout), an unused public
method changed the producer's reference assembly. Every consumer's
reference assembly stayed the same. Every consumer's implementation DLL
and portable PDB changed, even with identical method bodies.

Roslyn [records each file-backed reference](https://github.com/dotnet/roslyn/blob/3d56c95bad984d562e02812340f7f0b9c7d11723/src/Compilers/Core/Portable/PEWriter/MetadataWriter.PortablePdb.cs#L945-L1014)
in its debug data, including timestamp, image size and module version ID.
The [PE writer](https://github.com/dotnet/roslyn/blob/3d56c95bad984d562e02812340f7f0b9c7d11723/src/Compilers/Core/Portable/PEWriter/PeWriter.cs#L196-L298)
puts the PDB identifier and checksum in the DLL before calculating the
DLL's own deterministic identity. Keeping yesterday's files loses that
information. Recompiling every method to update it is unnecessary if we
can independently prove binding, diagnostics and code generation unchanged.

The [relinker](../Offline/DebugRelink.cs) updates one reference record,
then recomputes the PDB and PE identities in order, on private copies.
The test is exact file equality, not a comparison that ignores differing
bytes. This narrow prototype assumes unsigned deterministic output with
external SHA256 portable PDBs. A real implementation belongs in Roslyn's
writer with retained fixup locations, not a postprocessor for arbitrary
assemblies. Signed, embedded, additional module and multiple-reference
changes are outside the demonstrated scope.

## What a compiler must prove

The [index](../Offline/LookupIndex.cs) compares declared methods and
evaluated constants, then checks consumer names and bound calls. This is
an intentionally falsifiable model of the fixture, **not a C# dependency
specification**. A symbol that didn't exist yesterday can win today's
overload resolution. Implicit calls may have no identifier token at all.
An attribute, a generator or an analyzer can change output or diagnostics
without a signature change.

Invest next in recording successful **and failed** lookups, overload
candidate sets and implicit operations in the binder. Track generator
queries and diagnostic dependencies separately. Rerun unknown observers;
if their outputs change, feed them back into compilation. Only after those
checks can a consumer reuse code and refresh provenance. Keep complete
recompilation for unsupported cases.

The promotion gate is zero wrong predictions on real edits, including
failed builds, followed by lower time through verified execution **with**
indexing, generator work and deployment charged. Compare this against
[the existing reference-byte boundary](001-planner.md). For fresh builds
there is no previous consumer to reuse; the separate opportunity is to
persist validated intermediate products across processes and machines.
