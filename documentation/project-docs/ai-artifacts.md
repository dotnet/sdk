# AI artifacts: ownership, changes, and retirement

AI artifacts are repository files that tell AI agents and agentic automation how to work
in this repository. Agents act on them as instructions, so stale or wrong guidance
directly produces wrong changes. Treat AI artifacts like source code: they have owners,
get reviewed, are validated and audited, and are deleted when they no longer earn their keep.

## AI artifact paths

- `AGENTS.md`
- `.github/memory/`
- `.agents/skills/**/SKILL.md`
- `.github/agents/*.agent.md`
- `.github/workflows/*.md`
- `.github/workflows/shared/*.md`
- `.github/copilot/settings.json`

Each artifact has one job. Before adding content, find the layer that already owns
the subject: the [`update-docs` skill](../../.agents/skills/update-docs/SKILL.md)
describes what belongs in memory, `AGENTS.md`, skills, agents, and contributor
documentation. Link to the owning artifact instead of copying its content.

## Ownership

[`CODEOWNERS`](../../CODEOWNERS) is the source of truth. Its `# AI` section assigns
`.github/`, `.claude/`, `.agents/`, and every `AGENTS.md` and `SKILL.md` file to the
AI artifact owners. The `AGENTS.md` and `SKILL.md` patterns match at any depth and
follow the area entries, so they also take precedence for area instruction files.

## Requesting a change

Propose changes to AI artifacts like any other change: open a pull request, or open an
issue with the `Area-AIEngineering` label.

## Review expectations

Get approval from an owner listed in [`CODEOWNERS`](../../CODEOWNERS) for each changed
artifact, plus an area owner for area-specific guidance. Reviewers check that:

- **Claims are grounded.** Important architecture, product, and ownership claims link to
  primary sources, as required by
  [Grounding architecture and product claims](../../AGENTS.md#grounding-architecture-and-product-claims).
- **Content lives in one place.** The change puts content in the owning layer and links
  to existing guidance instead of duplicating it.
- **Guidance is actionable and scoped.** It states what is specific to this repository,
  not general knowledge an agent already has, and does not conflict with the root
  [guardrails](../../AGENTS.md#guardrails).
- **The change was validated** as described in the next section.

## Validation

- **Markdown links.** Every local link must resolve to an existing file and heading. The
  [`check-markdown-links` workflow](../../.github/workflows/check-markdown-links.yml)
  checks Markdown files on pull requests, except paths it ignores such as
  `.github/workflows` and `eng/common`. Check links in ignored paths manually.
- **Skills.** Run `dotnet .agents/skills/ValidateSkill.cs <skill-dir>` and follow the
  checklist in [`.agents/skills/AGENTS.md`](../../.agents/skills/AGENTS.md).
- **Memory.** Keep [`INDEX.md`](../../.github/memory/INDEX.md) listing exactly the
  memory files that exist, and give each file accurate `coverage:` frontmatter.
- **Agentic workflows.** Regenerate the `.lock.yml` with `gh aw compile` and commit it
  with the source change; never hand-edit it. Compile on Linux or macOS
  ([known issue](../../.github/memory/KNOWN_ISSUES.md#gh-aw-compile-must-run-on-linux-or-macos-never-windows)).
- **Behavior.** For a new or materially changed skill, agent, or workflow, try it on at
  least one representative task and summarize the result in the PR description.

## Periodic audit

Per-change review and CI catch problems in the files a pull request touches. They do not
catch artifacts that drift as the code around them changes, or the same guidance growing
in several layers over time. A periodic audit covers every artifact.

- **Cadence.** Once per calendar quarter, and before relying on AI artifacts for a new
  release branch if the last audit is more than a quarter old.
- **Owner.** The AI artifact owners in [`CODEOWNERS`](../../CODEOWNERS) run the audit.
  They can ask area owners to confirm area-specific guidance.
- **Tracking.** Open an `Area-AIEngineering` issue named `AI artifact audit: <year> Q<n>`,
  copy the checklist below into it, and link the follow-up pull requests and issues.
  Close the issue when every item is resolved or tracked.
- **Scope.** Every path listed in [AI artifact paths](#ai-artifact-paths).

Audit checklist:

- [ ] **Duplication.** Find guidance repeated across layers, such as the same rule in root
  `AGENTS.md`, memory, an area `AGENTS.md`, and a skill. Keep it in the owning layer
  and replace the copies with links.
- [ ] **Staleness.** Confirm that referenced paths, commands, MSBuild targets, options,
  skills, agents, and workflows still exist and that important claims still match their
  primary sources. Confirm that [`INDEX.md`](../../.github/memory/INDEX.md) lists exactly
  the memory files that exist and that each `coverage:` field is accurate.
- [ ] **Conflicts.** Find area guidance that contradicts the root
  [guardrails](../../AGENTS.md#guardrails) or another artifact, and resolve it.
- [ ] **Automated signals.** Review recent results from the
  [`check-markdown-links`](../../.github/workflows/check-markdown-links.yml) and
  [`validate-skills`](../../.github/workflows/validate-skills.yml) workflows, and check
  links in paths that `check-markdown-links` ignores.
- [ ] **Recurring corrections.** Look for review comments or agent mistakes that keep
  recurring, and fix their cause in the owning artifact, as the
  [correct-once](../../AGENTS.md#keeping-ai-context-and-docs-in-sync) guidance requires.
- [ ] **Value.** Apply the [retirement criteria](#retiring-an-artifact) to every artifact,
  and start a retirement for each one that meets them.

Fix small problems in the audit's pull requests. Track larger work in separate
`Area-AIEngineering` issues linked from the audit issue.

## Retiring an artifact

Retire an artifact when it:

- describes code, commands, or workflows that no longer exist
- duplicates or has been superseded by another artifact
- repeatedly leads agents to wrong results and cannot be corrected
- has no owner who can confirm that it is still accurate
- no longer provides value over the base AI model

If you are not sure whether an artifact should be retired, open an `Area-AIEngineering`
issue that proposes the retirement and let the owners decide.

To retire an artifact, open one pull request that:

1. **States the reason.** Name the retirement criterion that applies and link the audit or
   proposal issue, if any.
2. **Keeps valid content.** Move guidance that is still accurate and useful to the artifact
   that owns its subject. Do not keep a copy in both places.
3. **Deletes the artifact.** Remove the file instead of marking it deprecated, because
   agents still follow text that is marked deprecated. Delete a skill's whole directory,
   including its references and scripts. Delete an agentic workflow's `.md` source and its
   generated `.lock.yml` together.
4. **Removes references.** Search the repository for the artifact's path and name, and
   update links, plain-text mentions such as skill names in `AGENTS.md` files, the memory
   [`INDEX.md`](../../.github/memory/INDEX.md), and any `CODEOWNERS` entries. The
   [`check-markdown-links`](../../.github/workflows/check-markdown-links.yml) workflow
   finds broken links, but not plain-text mentions.
5. **Gets owner approval** as described in [Review expectations](#review-expectations).
