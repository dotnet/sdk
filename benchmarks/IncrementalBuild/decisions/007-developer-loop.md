# 007: Deliver a local tool and measure the actual save loop

Use a .NET tool rather than a new SDK command. It can be installed into a
private directory and removed without changing the SDK or the application.
The command, the stdin integration protocol and the benchmark all use the
same [build plan](../BuildPlan.cs). Match the hosted compiler by SDK version
and location at runtime, not the absolute path on the packaging machine.

The [developer loop](../DeveloperLoop.cs) waits for editor events, then
asks the plan to validate actual inputs. A notification is a wake-up, not
proof of what changed. Avoid running the application on fallback, compiler
failure or an invalid plan. Launch a real process after a successful change;
do not describe this as an in-process live update. Scope the initial tool
to trusted workspaces and a single writer. No background server or network
listener survives the session.

Use opt-in [package inspection](../PackageInputs.cs) for direct and
transitive dependencies. Do not infer replay safety just from a literal
version: check the resolved version, assets, package file inventory, project
extensions and managed output names. This relies on the external cache and
restore resolution being immutable while the session is open. Do not group
these projects or change their deployment layout.

Measure [save to observed answer](../Feedback.cs) separately from build
request to process exit. A fast compiler cannot recover time spent waiting
for file notifications. Compare restarts to restarts, not Hot Reload. Never
mix polling and native notification results into the same comparison.
