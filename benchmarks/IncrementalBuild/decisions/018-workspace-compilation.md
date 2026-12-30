# 018: Compile the workspace, not one project at a time

**Decision: pursue it, inside Roslyn.** One process that sees every
project compiled 1,000 assemblies about 1.8 times faster than the
compiler server's own request handler. The assemblies were identical,
byte for byte. This is compiler time only, not a `dotnet build` result.

## Why

A 1,000-project build makes 1,000 independent compiler requests. Each one
parses its arguments, creates analyzers and generators, and decides how
to use the CPUs as if nothing else were running. The assemblies have to
stay separate. The setup doesn't.

## What we tried

The [probe](../Offline/Workspace.cs) captures real compiler command lines
from an SDK build, expands them to N projects and compiles them in
dependency order with the installed Roslyn. Both sides skip the pipe.

- **Server:** the installed server's request handler. It already shares
  framework metadata between requests.
- **Workspace:** Roslyn's own `CSharpCompiler`, but sharing analyzer and
  generator instances. It also passes `/parallel-` when there are at
  least as many projects ready as CPUs.

Turning off parallelism *inside* each small compilation helped. In a
profile, threads were spinning while they waited for tiny work items.

## Limits

- The projects are tiny, with one source file each. Heavier projects
  spend more of their time in binding and emit, which this doesn't share.
- We haven't compared warnings, errors or a failing project.
- Sharing generator instances assumes they hold no per-project state.
  That needs a compatibility rule before it can ship.
- The probe uses Roslyn internals through a friend assembly name. A
  product version belongs in the compiler server.

[Measurements](../results/README.md#workspace-compilation)
