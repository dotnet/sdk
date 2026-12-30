# 022: Reuse saved answers in CI

**Decision: saved answers no longer depend on the folder, the CI run or file
timestamps.** In a simulated CI run, with a new folder, commit and run ID, a
fresh 100-project build took 2.3 seconds, against 24.6 with `dotnet build`.

**This hasn't run in a real CI system yet.** The [worked example](../EXAMPLES.md#3-ci)
shows what changes between two runs.

## What stopped reuse before

[Saved shapes](021-saved-shapes.md) needed every input to be identical. CI
changes several on every run:

| What changes | What we do now |
| --- | --- |
| Checkout folder | Replace the old path with the new one, as we do for the commit |
| Run ID and similar variables | Ignore them unless the build read them |
| Checkout credentials in Git configuration | Compare only the Git settings that affect builds |
| Timestamps lost when files are copied | Save them separately and put them back |

## Which variables matter

MSBuild reports each environment variable that a project or target reads. A
small logger records those names while the SDK builds the stand-ins.

A variable is ignored only when **both** are true:

1. Its name is one that CI changes, such as `GITHUB_*`, `RUNNER_*`, `BUILD_*`,
   `SYSTEM_*` or `AGENT_*`.
2. MSBuild didn't read it.

Every other variable must still match. MSBuild can't see a task or NuGet
reading a variable directly, so ignoring everything it didn't report would be
unsafe. We searched the SDK's assemblies for the ignored prefixes. The uses
we found were for logging, telemetry, tests or finding the SDK, not for
deciding build outputs.

A new variable name also causes a rebuild, even if nothing reads it.

## Is it right?

- **34 change-by-change cases pass**, 11 of them new. They cover a new run,
  changed credentials, a moved folder, lost timestamps, and a version number
  that comes from the CI run. The 15 fallback cases still pass.
- **Four larger trees match byte for byte** after moving to a longer path, up
  to 100 projects and 3,928 files. The next `dotnet build` rewrote no
  assemblies.

## Limits

- **The simulation used one machine.** Packages, the SDK and the disk cache
  were already there. A new CI machine must also download them, and we
  haven't measured that or fetching the saved answers.
- **Machines must match.** The SDK path, home folder and other environment
  variables must be the same.
- **A shared cache must be trusted.** Anyone who can write to it can change
  what gets built. Pull requests from forks shouldn't be able to.
- Only GitHub Actions and Azure Pipelines variable names are recognized.
  Other systems will rebuild whenever their variables change.
- Folder paths with spaces or unusual characters aren't reused.
- NuGet's security check is still skipped, as described in [021](021-saved-shapes.md#limits).

Saved answers are small: about 750 KB on disk for a five-project solution, or
63 KB compressed.

## What's next

1. Reuse compiled projects whose inputs haven't changed. Compiling is now
   nearly all of the time.
2. Run it in a real CI system, including the downloads.
3. Try real repositories and count the reasons for falling back.

[Measurements](../results/README.md#saved-shapes-in-ci)
