# Architecture

How the build prototypes work and where their code is. For results, read the
[executive report](EXECUTIVE.md). To follow a small solution step by step,
read the [worked examples](EXAMPLES.md). For why we chose each design, follow the
decision links.

## The idea

**The SDK decides how to build. We avoid asking it the same question
twice.** Neither tool reimplements SDK targets. Each runs the real SDK,
records what it decided, and replays that for as long as it's safe.

![Build shapes is a new process for each build. It keeps SDK answers and compiled projects in a cache folder on disk. FastBuild is one process that stays running and keeps its plan in memory. It uses the SDK's compiler server.](illustrations/architecture.svg)

| | Build shapes | FastBuild |
| --- | --- | --- |
| **For** | Fresh builds: new clones, CI, clean trees | Repeated edits to one app |
| **Process** | A new one for each build, then it exits | One, running until you quit |
| **Remembers in** | A cache folder on disk (optional) | Memory |
| **Asks the SDK about** | One stand-in per kind of project | The whole app, once |
| **Compiles with** | The workspace compiler, in its own process | The SDK's compiler server |
| **Run it with** | A benchmark script | An installable `dotnet` tool |
| **Status** | Prototype, Linux | Preview 3, mainly Linux |

They are **separate programs** and don't share plans. Joining them is a
goal, not something we've built.

## What is a shape?

A shape is a **description of how to build a kind of project**. It isn't a
process or a cache. The cache is a folder that stores what the SDK said about
each shape, so a later build doesn't have to ask.

| | Where it is | How long it lasts |
| --- | --- | --- |
| Build shapes itself | A process | One build |
| Loaded references and analyzers | That process's memory | One build |
| SDK answers | Disk, `$SHAPES_CACHE/<key>/` | Until you delete them |
| Compiled projects | Disk, `$SHAPES_CACHE/compiled/` | Until you delete them |

You run it in place of `dotnet build`. Set `SHAPES_CACHE` to a folder to
turn on both disk caches:

```bash
SHAPES_CACHE=~/.shapes bash Offline/probe.sh "$sdk" "$ref" shapes build /repo/App/App.csproj
```

Each build then asks two questions, in this order:

1. **Do we know how to build these projects?** The key is a hash of the SDK,
   shapes, settings and environment. Source code isn't in it. If there's no
   match, the tool runs `dotnet build` on the stand-ins and saves the answers.
2. **Have we already compiled this project?** Asked for each project. The key
   is a hash of its source, references and compiler options. If there's no
   match, the workspace compiler compiles it and the result is saved.

| What you changed | SDK answers | Compiled projects |
| --- | --- | --- |
| Nothing, or only the commit | Reused | All reused |
| A method body in one project | Reused | All but that project reused |
| The repository's folder | Reused | None reused: debug files contain the path |
| A shared setting such as `Nullable` | Asked again | Affected projects compile again |

Without `SHAPES_CACHE`, every build asks the SDK about each shape and
compiles every project. It is still usually faster than `dotnet build`,
because the SDK sees only a few projects.

## Where the workspace compiler fits

It is the compile step in Build shapes. Shapes work out *what* to compile,
and the workspace compiler does the compiling. It gets the projects that
weren't in the cache.

An ordinary build sends each project to the compiler server as a separate
request. The workspace compiler is a small layer over Roslyn's own
command-line compiler that sees all the projects at once, so it can:

- create analyzers and source generators once and share them
- compile independent projects side by side, instead of splitting up each one

Like the server, it also loads each reference file once and shares it.

Every project still gets its own assembly. In a compiler-only test with
1,000 tiny projects this was about 1.8 times faster than the server's request
handler, with identical assemblies ([decision 018](decisions/018-workspace-compilation.md)).

It runs inside the Build shapes process, so everything it loaded is lost when
the build ends. That's one reason to move it into the compiler server,
which stays running. **FastBuild doesn't use it.**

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
   order, handling independent projects in parallel. For each one,
   `CompiledCache` looks for a saved result and updates the commit and
   reference identities inside it. If there isn't one, `WorkspaceCompiler`
   compiles the project. `WriteOutputs` fills `bin`.

The result is the same `bin` and `obj` layout the SDK would produce, so an
ordinary `dotnet build` can carry on from it.

| File | Contains |
| --- | --- |
| [Shapes.cs](Offline/Shapes.cs) | Steps 1, 3, 4 and 5, and falling back |
| [ShapeCache.cs](Offline/ShapeCache.cs) | Step 2 |
| [CompiledCache.cs](Offline/CompiledCache.cs) | Saved compiled projects, in step 5 |
| [WorkspaceCompiler.cs](Offline/WorkspaceCompiler.cs) | The workspace compiler, in step 5 |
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

The [roadmap](ROADMAP.md) tracks all of this with a test for each item.

- **Real repositories.** All results use generated projects or templates.
- **A real CI run.** Reuse across folders, commits and runs works, but only in
  a simulation on one machine. Nothing uploads or downloads the cache yet.
- **A supported way in.** Build shapes compiles against Roslyn internals. A
  product version needs a Roslyn API or needs to live in the compiler server.
- **Compiled projects in CI.** They are reused only in the same folder, and CI
  often uses a new one.
- **Cache cleanup.** Nothing deletes old entries.
