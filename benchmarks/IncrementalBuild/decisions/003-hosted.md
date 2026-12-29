# 003: Reuse the SDK compiler task and precompute deployment

Accepted as an opt-in experiment, 2026-12-29.

The journal reduced the 18-project no-op to well under a millisecond at
the median. Yet even the smallest edit launched a `dotnet csc.dll /shared`
client, and updating a shared dependency of 1,000 projects checked each
written path against up to 1,000 project directories.

Use the SDK's public `Csc` task with the saved response file. It already
implements the client/server protocol, tool fallback and diagnostic parsing.
Load it at its actual SDK location so it finds the matching compiler and
server. Never load the task from the project or guess at the compiler pipe.
Use the legacy client if the build used another compiler installation.

Build a list of actual deployment destinations during capture, requiring
that the SDK produced each expected file. Track the precise allowed writes
of each compile in a hash set. Checking post-compile changes against this
set avoids the previous quadratic search and no longer permits arbitrary
changes elsewhere under bin or obj. Keep physical per-project copies for
now so a successful result can be compared against a regular build.

Tradeoffs: the driver depends on SDK-local task assemblies. The original
serial host temporarily changed the process working directory. The packaged
tool instead supplies the project directory via each task's `TaskEnvironment`
and locates the matching SDK relative to the installed runtime. The compiler is
still out of process. This is not Roslyn method-level incremental compilation.
The two changes were measured together; the results do not isolate each
change's contribution. See the [ledger](../results/README.md).
