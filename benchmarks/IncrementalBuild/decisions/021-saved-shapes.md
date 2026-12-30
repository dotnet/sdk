# 021: Reuse what the SDK said last time

**Decision: save the SDK's answers and reuse them only when every input we
track is unchanged.** At 100 projects this cuts a repeat fresh build to
2.5 seconds, from 6.4 with [build shapes](020-build-shapes.md) alone and
24.3 with `dotnet build`. It's off unless `SHAPES_CACHE` names a folder.

![At 100 projects dotnet build takes 24.3 seconds, build shapes 6.4 and saved shapes 2.5.](../illustrations/saved-shapes.svg)

## Why

Build shapes runs the SDK on a few stand-in projects. That was still over
half the time, and the answer rarely changes: editing code, adding a file
or making a commit doesn't alter what the SDK decides.

This isn't a compiled-output cache. **Every project is still compiled from
its current source.** Only the SDK's decisions are reused.

## What is checked before reuse

| Input | How |
| --- | --- |
| SDK, packs and workloads | SDK version, and the names of everything installed |
| Projects | The text of each shape and the shapes it references |
| Shared files | `Directory.*`, `global.json`, NuGet and editor configuration, up to the disk root |
| Machine | All environment variables, user NuGet configuration |
| Git | Repository, branch, remotes, and user and system configuration |
| Packages | Still in the package folder with the same recorded hash |
| Saved files | A hash of their contents and timestamps |

The commit ID is the exception. It appears in every assembly, so we
replace the old ID with the new one instead of starting again.

**If an input can't be tracked, nothing is saved or reused.** That covers
floating package versions, properties that call functions or name files,
shared items, Git worktrees and submodules. The build still works, but
runs the SDK on the stand-ins.

## Is it right?

- **23 change-by-change cases pass.** Each checks that results are reused
  or rebuilt as expected, then compares every file with an ordinary build.
  They include commits, new projects, package changes, Git URL rewrites
  and damaged saved files.
- **Four larger trees match too**, up to 100 projects and 3,928 files.
  The next `dotnet build` rewrote no assemblies.

Reviewing the code found two missed inputs that the first tests didn't:
user Git configuration and properties that name other files. Both now have
cases. **There may be more**, which is the main risk of this approach.

## Limits

**[Decision 022](022-portable-shapes.md) removed the first two.**

- **It won't help most CI yet.** CI sets variables such as run IDs that
  change every time, and any changed variable means no reuse. The fix is
  to learn which variables the SDK actually read.
- **Results are tied to one folder path.** Sharing between machines needs
  the path replaced, as we do for the commit.
- **New security advisories aren't reported** for unchanged packages. NuGet
  checks for them during restore, which reuse skips. A real version needs
  a separate check or an expiry.
- **Installed SDK files are trusted.** Editing one in place isn't noticed.
- Old entries are never deleted.
- The limits of build shapes still apply: irregular projects use ordinary
  `dotnet build`.

## What's next

1. Track only the environment variables that were read, then replace the
   root path. Together these allow a shared cache for CI and new clones.
2. Compiling is now almost all of the remaining time, so reuse compiled
   projects whose inputs haven't changed.
3. Try real repositories and count the reasons for falling back.

[Measurements](../results/README.md#saved-shapes)
