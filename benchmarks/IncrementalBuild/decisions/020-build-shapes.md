# 020: Run the SDK once per kind of project

**Decision: keep going with build shapes.** Run the real SDK on one
stand-in for each distinct kind of project, derive every other project's
files from it, and compile everything in one process. At 100 projects a
fresh build took 7.0 seconds instead of 25.2. This is a prototype for
simple projects, not a replacement for `dotnet build`.

![Three stand-ins go through the SDK, then 100 projects compile in one process. Fresh builds at 50 and 100 projects take less than half as long.](../illustrations/shapes.svg)

## The idea

MSBuild treats every project as unique. Most aren't. In the 100-project
test, 98 libraries differ only in name, path and source files, yet the SDK
evaluates and runs targets for each one.

1. **Group.** Read the project files. Projects with the same settings and
   the same kinds of dependencies share a *shape*.
2. **Ask the SDK.** Generate one small stand-in project per shape and run
   an ordinary `dotnet build` on them. Capture its files and compiler
   command lines.
3. **Check.** Rebuild the stand-ins' own files from our rules. If anything
   differs from what the SDK wrote, stop and use `dotnet build`.
4. **Derive.** Write each real project's restore, build and output files.
5. **Compile** all projects in one Roslyn process
   ([decision 018](018-workspace-compilation.md)).

The SDK still decides everything. We don't reimplement its targets.

## Is the output right?

We build each test tree both ways at the same path and compare every file
under `bin` and `obj`. Every file we compared matched, about 3,750 in the
largest tree.
A following `dotnet build` rewrote no assemblies, and a later source edit
rebuilt correctly.

Two kinds of binary cache are left out on purpose (`*.assets.cache` and
`*.AssemblyReference.cache`). The SDK recreates them on its next build.

## What decides a shape

The first version grouped projects by the exact shapes they referenced.
In a layered graph every layer then became new shapes, and **59 projects
needed 49 stand-ins**. That defeats the purpose.

Now a shape is the project's settings, the kinds it references directly,
and the set of such descriptions in everything it depends on. The same
graph needs **17**.

**Packages are still a problem.** NuGet picks versions by distance in the
graph, so projects that depend on packages keep the stricter grouping.
With two versions of one package in the graph, 59 projects needed 56
stand-ins. Relaxing this when each package has only one version is the
next change to try.

## When it steps aside

It runs ordinary `dotnet build` and prints the reason when it sees
conditions, custom targets, shared files that can treat projects
differently, resources, renamed assemblies, packages with build logic,
existing `bin` or `obj` folders, or any SDK output it has no rule for.
Real repositories often have some of these, so **expect many to fall back
today**. We haven't measured how many.

The self-check isn't enough on its own. It missed that NuGet lists
packages before projects, because our stand-in names happened to sort
last. The full comparison caught it.

## Rejected

- **Warm up the compiler while the SDK runs.** Compiling got slightly
  faster and the SDK phase slower by about as much. Both CPUs were
  already busy. It may be worth retrying on more cores.

## What's next

- **Keep the templates between builds.** More than half of the remaining
  time is the SDK building stand-ins. A saved, revalidated template would
  skip that. It must recheck every input first
  ([decision 013](013-shared-work.md)).
- **Loosen package grouping**, as above.
- **Test on real repositories** and count the fallback reasons.
- **Run 1,000 projects.** We haven't, because this machine is short on
  disk. Compile time still grows with project count, so the 10-second
  target needs more work.

[Measurements](../results/README.md#build-shapes)
