# From prototype to real

**Build shapes is a prototype.** It is fast and exact on projects we generated,
and it accepts almost no real ones: **1 of 222** projects across ten
well-known repositories. This page lists what has to be true before anyone
should depend on it, what we skipped to get this far, and what belongs in
MSBuild, Roslyn, the SDK or NuGet instead.

- [How we track it](#how-we-track-it)
- [Requirements](#requirements)
- [Shortcuts we took](#shortcuts-we-took)
- [Work for MSBuild, Roslyn, the SDK and NuGet](#work-for-msbuild-roslyn-the-sdk-and-nuget)

## How we track it

Every requirement has a **gate**: a command that passes or fails, or a number
with a target. A requirement is done when its gate passes, not when the code
is written.

1. Run the gates. Setup is in the [worked examples](EXAMPLES.md#try-it).
2. Add a row to [`results/roadmap.csv`](results/roadmap.csv) with the commit.
   `uncommitted` marks runs made before the code was committed.
3. Update the tables here in the same commit.

**Order of work:** wrong output first, then coverage, then speed. A build that
is refused is slow. A build that is wrong is unacceptable, so nothing that
makes the tool accept more projects lands while the `edges` gate fails.

## Requirements

| # | It's real when | Gate | Now | Target |
| --- | --- | --- | ---: | ---: |
| 1 | It never differs from `dotnet build` | `shapes check edges`: wrong results | **2 of 78**, both since refused. Full rerun of 81 in progress | 0 |
| 2 | Reused answers are never stale | `shapes check saved`: failures of 34 | rerun in progress | 0 |
| 3 | Reused assemblies are exact | `shapes check compiled`: failures | rerun in progress | 0 |
| 4 | It recovers from crashes and two builds at once | `shapes check fallback`: failures | **0 of 18**, before the latest refusals | 0 |
| 5 | It accepts real projects | `shapes survey`: accepted | **1 of 222** | 200 |
| 6 | It builds real repositories exactly | Repositories built and compared | **0 of 10** | 10 |
| 7 | It takes normal build options | `-c`, `-p:`, `-f`, `-r`, `--no-restore`, solutions | **0 of 6** | 6 |
| 8 | It does more than build | Test, publish, pack | **0 of 3** | 3 |
| 9 | It runs where people build | Linux, Windows, macOS | **1 of 3** | 3 |
| 10 | It works in a real CI system | Fresh machine, shared cache, including downloads | not run | under 2 s |
| 11 | It scales | 1,000 projects, fresh | not run | under 10 s |
| 12 | Falling back costs little | Extra time before `dotnet build` starts | not measured | under 100 ms |
| 13 | It uses supported APIs | Private Roslyn, MSBuild and NuGet details used | **8** | 0 |

Row 5 is an upper bound. The survey runs the checks a build makes before it
starts, without building anything.

### Why real projects are refused

A project can appear in several rows. Counts include problems in the projects
it references.

| Reason | Projects of 222 |
| --- | ---: |
| Computed values, such as `$(Version)` | 203 |
| `PackageReference` with metadata or central versions | 164 |
| Conditional groups | 161 |
| Shared build files that can treat projects differently | 161 |
| `TargetFrameworks` | 120 |
| `None` items | 119 |
| `GenerateDocumentationFile` | 111 |

**There are 144 different reasons, and fixing them one at a time won't work.**
Fixing the 10 most common would get 5 projects accepted. Fixing 20 gets 53, and
it takes 51 to reach 160. The [full list](results/survey.csv) shows each
step, for [these commits](results/survey-commits.csv).

So the next step is a different approach, not more rules: **let the real SDK
build an unusual project once, record what it did, and replay that** while
nothing but C# source changes. Ordinary projects would still share stand-ins.

## Shortcuts we took

### Fixed: these could give a wrong build

We wrote unusual but legal projects and compared each with `dotnet build`.
**The first run of 71 found 14 wrong results, and later runs found 3 more.**
Each one is now exact or refused.

| Shortcut | What went wrong | Now |
| --- | --- | --- |
| Looked for `*.cs` only | `Extra.CS` was silently left out on Linux | Exact |
| Built the stand-ins through a solution | `Configuration` was set too early, so Release settings and some conditions were ignored | Exact |
| Assumed the SDK's default source rules | `DefaultItemExcludes` was ignored | Refused |
| Assumed deterministic builds with portable PDBs and reference assemblies | Other settings crashed or gave different files | Refused |
| Didn't check names | Names differing only by case, quotes, or `Shape000x` | Refused |
| Assumed at least one source, and each reference listed once | Different files | Refused |
| Assumed the SDK writes only to `bin` and `obj` | A lock file was lost, and an XML documentation file described the stand-in | Refused |
| Left partial output after a crash | The next build could trust it | Cleaned up |
| Let two builds share a tree | They could overwrite each other | The second waits |

### Open: could still give a wrong build

No known failures here, but nothing proves these safe yet.

| Shortcut | What would close it |
| --- | --- |
| A task that reads an environment variable directly isn't noticed, for names CI changes such as `GITHUB_*` | Track task inputs in MSBuild |
| Editing an installed SDK, pack or package in place isn't noticed | Compare contents, or a cheap stamp |
| Reused answers skip NuGet's security audit and its warnings | Run the audit separately on every build |
| One analyzer or generator instance serves every project, assuming it keeps no state | Load a new one per project, or test the common ones |
| The commit is found by searching for its text | Ask the SDK which values contain it |
| A project inside another project's folder hasn't been tested | Add it to `edges` |
| Anyone who can write to the cache can change a build | Signed entries, or a cache only trusted builds write |

### Open: works only in a narrow case

- One unusual project sends the **whole build** to `dotnet build`.
- An existing `bin` or `obj` does too, so it only helps fresh builds.
- One `.csproj` using `Microsoft.NET.Sdk`, on Linux, with ASCII folder names.
- Reusing compiled projects needs the same folder path.
- Cache entries are never deleted.
- Falling back deletes the `bin` and `obj` it created. A build interrupted by
  a crash is cleaned up only by the next shapes build, **not by a plain
  `dotnet build`**.

### Open: copied from private code

These can break with any SDK update. Before reusing anything, the tool derives
each stand-in's files by these rules and compares them with what the SDK wrote.
A mismatch means falling back. That check only covers what the stand-ins
exercise, so a rule for something they lack could still drift unnoticed.

- NuGet's restore hash and MSBuild's `Hash` task
- Shortened `.Up2Date` names and reference order
- Launcher patching and JSON order
- PE and PDB patching, checked separately by reversing each patch
- Roslyn's compiler driver, reached by using the name of one of its test projects

### What the comparisons leave out

- `*.assets.cache` and `*.AssemblyReference.cache` aren't written. The SDK
  recreates them.
- `FileListAbsolute.txt` is compared without regard to order.
- Console output doesn't match `dotnet build`. The `edges` gate compares
  warnings and errors that have a source location.
- Timings come from generated projects on one shared 2-CPU Linux machine.

## Work for MSBuild, Roslyn, the SDK and NuGet

These help everyone, including people who never use this tool. "Tried" links to
an experiment. "Needed" is work the prototype currently has to work around.

### MSBuild

| Change | Why | Status |
| --- | --- | --- |
| **Record every input a target or task reads** | Replay is only safe when nothing is missed. The biggest gap here | Needed |
| Record and replay one project's result | Replaces stand-ins and guessing | Needed |
| Read finished results instead of scheduling a request | 69 nested calls became 35 local reads | [Tried](decisions/015-project-queries.md) |
| Faster scheduler lookups | Large graphs spend time finding ready work | [Tried](decisions/011-scheduler.md), needs a repeat run |
| Share target registration between projects | Same SDK targets are registered for each project | [Tried](decisions/013-shared-work.md) |
| Pause and resume evaluation | Discover the graph without finishing every project | [Tried](decisions/017-resumable-evaluation.md), engine not built |

### Roslyn

| Change | Why | Status |
| --- | --- | --- |
| **Compile many projects in one request** | 1,000 small projects compiled 1.8 times faster | [Tried](decisions/018-workspace-compilation.md), compiler only |
| Don't recompile when only a reference's identity changed | One new commit changes every PDB, so everything recompiles | [Tried](decisions/014-compiler-fanout.md) in part |
| Faster first compile | The first compile in a process costs about a second more | Needed, cause not measured |
| A public API for both | We rely on private types today | Needed |

### SDK, tasks and targets

| Change | Why | Status |
| --- | --- | --- |
| **Turn off tiered PGO for one-shot builds** | 35-38% faster at 50 and 102 projects | [Tried](decisions/019-tiered-pgo.md), needs other machines |
| Keep the commit out of compiler inputs | Stamp it at the end, so a new commit doesn't recompile everything | Needed |
| Declare what each task reads and writes | Makes replay safe for the SDK's own targets | Needed |
| Same output in any folder | Lets machines share compiled projects | Needed |
| Reuse the reference conflict plan | The same framework comparison runs for each project | [Tried](decisions/013-shared-work.md) |

### NuGet

| Change | Why | Status |
| --- | --- | --- |
| Share restore results between projects | Most projects resolve the same packages | Needed |
| Choose versions without using graph distance | Projects with the same packages could share stand-ins. **Breaking**, so central versions may be the practical answer | Needed |
| Run the security audit on its own | Reused answers skip it today | Needed |
