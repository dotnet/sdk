# 006: Treat source grouping as migration, not scheduling

Keep as an explicit experiment. Do not change the default assembly graph.

Even a perfect warm scheduler still pays for the first project builds and for
loading hundreds of assemblies on every application restart. Test the cost of
those boundaries directly: [copy a constrained source graph](../GroupProjects.cs)
to a new workspace with fewer SDK projects. Leave the entry point and shared
producer separate. Preserve all source files and all original call sites.
Charge the migration to first use. Keep the original graph untouched.

The [sweep](../results/README.md#source-grouping) meets both latency goals for
some group counts, but the best first-use result isn't the best constant-edit
result. The recurring shared edit is deliberately **outside** the merged
libraries. A [follow-up inside a group](../results/README.md#what-if-the-changed-method-is-inside-a-group)
raised p95 to 336 ms for the single group versus 80 ms with 32. Choose
boundaries by change frequency, dependency fanout and assembly constraints,
not just file count.

Grouping changes assembly identity, visibility of internals, name resolution,
assembly attributes, initialization and reflection. A clean rebuild compares
against the *new* graph only. A correct numeric answer is necessary but cannot
prove migration safety. Require explicit developer review and application
tests before using the copy. Do not apply this to packages or public contracts.
