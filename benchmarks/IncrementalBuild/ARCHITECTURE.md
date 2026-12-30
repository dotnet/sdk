# Architecture

How the build prototypes work and where their code is. For results, read the
[executive report](EXECUTIVE.md). To follow a small solution step by step,
read the [worked examples](EXAMPLES.md). For why we chose each design, follow the
decision links.

## The idea

**The SDK decides how to build. We avoid asking it the same question
twice.** Neither tool reimplements SDK targets. Each runs the real SDK,
records what it decided, and replays that for as long as it's safe.

![Build shapes handles fresh builds and FastBuild handles edits. Both ask the SDK first, reuse its answer, compile with Roslyn, and use dotnet build when unsure.](illustrations/architecture.svg)

| | Build shapes | FastBuild |
| --- | --- | --- |
| **For** | Fresh builds: new clones, CI, clean trees | Repeated edits to one app |
| **Asks the SDK about** | One stand-in per kind of project | The whole app, once |
| **Remembers in** | A folder on disk (optional) | Memory, until the session ends |
| **Compiles** | Everything, in its own process | Changed projects, in the SDK's compiler server |
| **Run it with** | A benchmark script | An installable `dotnet` tool |
| **Status** | Prototype, Linux | Preview 3, mainly Linux |

They are **separate programs** and don't share plans. Joining them is a
goal, not something we've built.

## Build shapes: fresh builds

Most projects in a repository differ only in name, folder and source code.
Those projects share a *shape*, so the SDK needs to see only one of them.

1. **Read the projects.** `ShapeGraph` parses the project files, follows
   references and refuses anything irregular. It gives each project a shape.
2. **Look for saved answers.** `ShapeCache` hashes every input it tracks:
   SDK, shapes, shared settings, environment, Git and NuGet configuration.
   A match skips step 3. The folder, commit and CI run may differ.
3. **Ask the SDK.** `ShapeTemplates.RunSdk` writes one small stand-in
   project per shape under `.shapes/` and runs `dotnet build` on them.
   `Shapes.targets` records compiler command lines and hash inputs.
   `Verify` then recreates the stand-ins' own files. They must match exactly
   before anything is used or saved.
4. **Derive.** `WriteInputs` fills in the names, paths and references of
   every real project, and writes its restore and `obj` files.
5. **Compile.** `ShapeBuild.Compile` goes through the graph in dependency
   order, compiling independent projects in parallel. `WorkspaceCompiler`
   is Roslyn's own command-line compiler, sharing references and analyzers
   between projects. `WriteOutputs` fills `bin`.

The result is the same `bin` and `obj` layout the SDK would produce, so an
ordinary `dotnet build` can carry on from it.

| File | Contains |
| --- | --- |
| [Shapes.cs](Offline/Shapes.cs) | Steps 1, 3, 4 and 5, and falling back |
| [ShapeCache.cs](Offline/ShapeCache.cs) | Step 2 |
| [WorkspaceCompiler.cs](Offline/WorkspaceCompiler.cs) | The shared compiler |
| [Shapes.targets](Shapes.targets) | What we record from the SDK |
| [ShapesCheck.cs](Offline/ShapesCheck.cs) | Comparison, reuse and fallback checks, and timing |

Decisions: [018 one compiler](decisions/018-workspace-compilation.md),
[020 shapes](decisions/020-build-shapes.md),
[021 saved answers](decisions/021-saved-shapes.md),
[022 reuse in CI](decisions/022-portable-shapes.md).

## FastBuild: the edit loop

1. **Plan.** The first request runs an SDK Rebuild. `Capture.targets`
   records each compiler invocation, and `BuildPlan` works out where every
   output is copied.
2. **Notice changes.** `DirectoryJournal` drains the Linux file
   notification queue at each request, then hashes what changed. A
   notification is a hint, never proof. `--scan` hashes everything instead.
3. **Compile what's needed.** `CompilerHost` calls the SDK's own `Csc` task.
   If a project's reference assembly didn't change, the projects that use it
   aren't recompiled.
4. **Copy and run.** `Deployment` updates the outputs. `DeveloperLoop`
   restarts the app when asked.

Changing a project file, shared setting or the set of source files discards
the plan, and the SDK makes a new one.

Decisions: [001 planner](decisions/001-planner.md),
[002 change tracking](decisions/002-journal.md),
[003 hosted compiler](decisions/003-hosted.md),
[007 developer loop](decisions/007-developer-loop.md).

## Rules both follow

- **Unsure means `dotnet build`.** Custom targets, conditions and unknown
  files aren't guessed at. The reason is printed.
- **Compare with the SDK.** Correct means the same files as an ordinary
  build, not just a program that runs.
- **Share decisions, not live state.** Project objects and task items are
  never reused between projects ([decision 013](decisions/013-shared-work.md)).
- **Check every input before reuse.** A missed input is the main risk in both
  designs.

## Work outside these tools

These branches change MSBuild or SDK targets. **Neither tool uses them.**

| Branch | Change | Status |
| --- | --- | --- |
| [Scheduler](https://github.com/dotnet/msbuild/tree/users/davidfowl/incremental-build-scheduler) | Find queued work faster ([011](decisions/011-scheduler.md)) | Needs a repeat run |
| [Resume](https://github.com/dotnet/msbuild/tree/users/davidfowl/incremental-build-resume) | Pause evaluation, then finish chosen projects ([017](decisions/017-resumable-evaluation.md)) | Full engine not built |
| [Target plan](https://github.com/dotnet/msbuild/tree/users/davidfowl/incremental-build-target-plan) | Share target registration ([013](decisions/013-shared-work.md)) | Not compared with reference plan |
| [Reference plan](https://github.com/dotnet/sdk/tree/users/davidfowl/incremental-build-reference-plan) | Share reference decisions in SDK targets | Not compared with target plan |

## What's missing

- **Real repositories.** All results use generated projects or templates.
- **A real CI run.** Reuse across folders, commits and runs works, but only in
  a simulation on one machine. Nothing fetches or shares saved answers yet.
- **A supported way in.** Build shapes compiles against Roslyn internals. A
  product version needs a Roslyn API or needs to live in the compiler server.
- **Reuse of compiled projects.** Build shapes always compiles everything.
