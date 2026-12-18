# Agent Skills

Skills live in `.agents/skills/<name>/SKILL.md` and follow the [agentskills.io specification](https://agentskills.io/specification.md).
`scripts/CheckRepoConventions.cs` checks the format: the name, the description, the length, no "When to use" heading, and no bash or Python scripts.
The [Validate Agent Skill Paths workflow](../../.github/workflows/validate-skill-paths.yml) rejects new files in the legacy .github/skills and .claude/skills folders.
For ownership, review, and retirement of skills, see [AI artifacts](../../documentation/project-docs/ai-artifacts.md).

Use your judgment for the things that the checks cannot find:

- A skill is useful only if it changes what an agent does.
  Before you add or keep a skill, try a representative task with the skill and without it.
  If the agent does the task equally well without the skill, delete the skill.
- Do not copy skills that the dotnet/skills marketplace already publishes.
- Write only what is specific to this repository.
  Do not explain what the agent already knows.
- Put deterministic steps in a script (PowerShell or a .NET file-based app), not in prose.
  Put rules that a check can find into a test.
- Write one sentence per line.