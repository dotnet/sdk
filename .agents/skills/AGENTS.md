# Agent Skills

When creating skills, follow:
- Agent skills specification: https://agentskills.io/specification.md
- Best practices: https://agentskills.io/skill-creation/best-practices.md

For ownership, review expectations, and retiring a skill, see [AI artifacts](../../documentation/project-docs/ai-artifacts.md).

## Structure

```
.agents/skills/skill-name/
├── SKILL.md          # Required: metadata + instructions
├── scripts/          # Optional: executable code
├── references/       # Optional: documentation
├── assets/           # Optional: templates, resources
└── ...               # Any additional files or directories
```

## Quick Checklist

- [ ] Put repository skills under `.agents/skills`.
  The [Validate Agent Skill Paths workflow](../../.github/workflows/validate-skill-paths.yml) rejects additions and renames into `.github/skills` and `.claude/skills`.
- [ ] Run `./.dotnet/dotnet .agents/skills/ValidateSkill.cs <skill-dir>` to validate format (install the repo-pinned SDK with `./restore.sh` or `restore.cmd` if needed).
  The [Validate Agent Skills workflow](../../.github/workflows/validate-skills.yml) checks every skill under `.agents/skills`.
- [ ] `description` describes what the skill does and when to use it.
  Skill body does not include "When to use this skill".
- [ ] Skill does not explain things the agent already knows.
  Focus on what's specific to the task at hand.
- [ ] Deterministic processes use scripts (for example, to fetch and format data from an API).
- [ ] Scripts use PowerShell or .NET file-based apps, not bash.
