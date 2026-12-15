# AI artifacts: ownership, changes, and retirement

AI artifacts are repository files that tell AI agents and agentic automation how to work
in this repository. Agents act on them as instructions, so stale or wrong guidance
directly produces wrong changes. Treat AI artifacts like source code: they have owners,
get reviewed, are validated, and are deleted when they no longer earn their keep.

## AI artifact paths

- `AGENTS.md`
- `.agents/skills/` (each skill's `SKILL.md` and its reference files and scripts)
- `.github/agents/*.agent.md`
- `.github/workflows/*.md`
- `.github/workflows/shared/*.md`
- `.github/copilot/settings.json`

Each artifact has one job. Before adding content, find the layer that already owns
the subject: [Agent documentation](../../AGENTS.md#agent-documentation) in the root
`AGENTS.md` describes what belongs in the root and area `AGENTS.md` files, skills, and
contributor documentation. Link to the owning artifact instead of copying its content.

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
  primary sources such as code, project files, design documents, issues, or pull requests.
- **Content lives in one place.** The change puts content in the owning layer and links
  to existing guidance instead of duplicating it.
- **Guidance is actionable and scoped.** It states what is specific to this repository,
  not general knowledge an agent already has, and does not conflict with the root
  [guardrails](../../AGENTS.md#guardrails).
- **Checkable rules are checks, not prose.** If a check can find a violation of a rule,
  the change adds the check instead of the prose, as described in
  [Agent documentation](../../AGENTS.md#agent-documentation).
- **The change was validated** as described in the next section.

## Validation

- **Markdown links.** Every local link must resolve to an existing file and heading. The
  [`check-markdown-links` workflow](../../.github/workflows/check-markdown-links.yml)
  checks Markdown files on pull requests, except paths it ignores such as
  `.github/workflows` and `eng/common`. Check links in ignored paths manually.
- **Repository conventions.** Run `.dotnet/dotnet scripts/CheckRepoConventions.cs`.
  It checks skill format, paths cited in `AGENTS.md` files, and other conventions, and
  the [`repo-conventions` workflow](../../.github/workflows/repo-conventions.yml) runs it
  on every pull request. For skills, also follow
  [`.agents/skills/AGENTS.md`](../../.agents/skills/AGENTS.md).
- **Agentic workflows.** Regenerate the `.lock.yml` with `gh aw compile` and commit it
  with the source change; never hand-edit it. Compile on Linux or macOS (for example,
  WSL).
- **Behavior.** For a new or materially changed artifact, run at least one
  representative task with the change and without it, and summarize the difference in
  the PR description. Keep the change only if agents do the task better with it.

## Retiring an artifact

Retire an artifact when it:

- describes code, commands, or workflows that no longer exist
- duplicates or has been superseded by another artifact
- restates a rule that a check now enforces
- repeatedly leads agents to wrong results and cannot be corrected
- has no owner who can confirm that it is still accurate
- no longer provides value over the base AI model

If you are not sure whether an artifact should be retired, open an `Area-AIEngineering`
issue that proposes the retirement and let the owners decide.
