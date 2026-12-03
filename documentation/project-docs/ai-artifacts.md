# AI artifacts: ownership, changes, and retirement

AI artifacts are repository files that tell AI agents and agentic automation how to work
in this repository. Agents act on them as instructions, so stale or wrong guidance
directly produces wrong changes. Treat AI artifacts like source code: they have owners,
get reviewed, are validated, and are deleted when they no longer earn their keep.

## AI artifact paths

- `AGENTS.md`
- `.github/memory/`
- `.github/skills/**/SKILL.md`
- `.claude/skills/**/SKILL.md`
- `.github/agents/*.agent.md`
- `.github/workflows/*.md`
- `.github/workflows/shared/*.md`
- `.github/copilot/settings.json`

Each artifact has one job. Before adding content, find the layer that already owns
the subject: the [`update-docs` skill](../../.github/skills/update-docs/SKILL.md)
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
- **Skills.** Run `dotnet .github/skills/ValidateSkill.cs <skill-dir>` and follow the
  checklist in [`.github/skills/AGENTS.md`](../../.github/skills/AGENTS.md).
- **Memory.** Keep [`INDEX.md`](../../.github/memory/INDEX.md) listing exactly the
  memory files that exist, and give each file accurate `coverage:` frontmatter.
- **Agentic workflows.** Regenerate the `.lock.yml` with `gh aw compile` and commit it
  with the source change; never hand-edit it. Compile on Linux or macOS
  ([known issue](../../.github/memory/KNOWN_ISSUES.md#gh-aw-compile-must-run-on-linux-or-macos-never-windows)).
- **Behavior.** For a new or materially changed skill, agent, or workflow, try it on at
  least one representative task and summarize the result in the PR description.

## Retiring an artifact

Retire an artifact when it:

- describes code, commands, or workflows that no longer exist
- duplicates or has been superseded by another artifact
- repeatedly leads agents to wrong results and cannot be corrected
- has no owner who can confirm that it is still accurate
- no longer provides value over the base AI model

If you are not sure whether an artifact should be retired, open an `Area-AIEngineering`
issue that proposes the retirement and let the owners decide.
