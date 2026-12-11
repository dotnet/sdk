# Agent Skills

Skills live in `.agents/skills/<name>/SKILL.md` and follow the
[agentskills.io specification](https://agentskills.io/specification.md). `node --test
.github/scripts/repo-conventions.test.js` checks the format (name, description, length,
no "When to use" heading, no bash or Python scripts), and the
[Validate Agent Skill Paths workflow](../../.github/workflows/validate-skill-paths.yml)
rejects new files in the legacy .github/skills and .claude/skills roots.

Judgment the checks cannot make:

- A skill earns its place only if it changes what an agent does. Before adding or keeping
  one, compare a representative task with and without it; if the agent succeeds without
  it, delete it. Do not duplicate skills from the dotnet/skills marketplace.
- Write only what is specific to this repository. Do not explain what the agent already
  knows.
- Put deterministic steps in a script (PowerShell or a .NET file-based app) instead of
  prose, and put rules that can be checked into a test.
