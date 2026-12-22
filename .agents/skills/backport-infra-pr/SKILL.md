---
name: backport-infra-pr
description: >-
  Backport a merged infrastructure fix (GitHub workflows, pipelines, eng scripts,
  required checks) from a dotnet/sdk pull request to every active servicing branch.
  Use when a CI or tooling fix on main or a release branch must also land on the
  supported release/*.*xx branches. Discovers branches, skips ones that already have
  the fix, confirms the plan, and requests backports with `/backport to`.
---

# Backport an Infra PR to Servicing Branches

Use the repository's [`/backport to <branch>`](../../../documentation/project-docs/developer-guide.md#backport-to-branch) workflow to perform each cherry-pick. This skill decides where to send the fix and tracks the results.

## Rules

- Do not comment, push, or open PRs until the user confirms the plan.
- The source PR must be merged; the backport workflow rejects unmerged PRs.
- Backport only the source PR. List related open or follow-up PRs as excluded rather than folding them in.
- If the change touches product code rather than infrastructure, stop and confirm with the user. Product servicing changes need separate approval.
- Never merge, approve, or bypass checks on the backport PRs.

## Workflow

### 1. Read the source PR

```bash
gh pr view <url> --json number,title,state,mergedAt,mergeCommit,baseRefName,files,body
```

Note the base branch, the changed files, and any linked PRs that are still open.

### 2. Find active servicing branches

```bash
pwsh .agents/skills/backport-infra-pr/scripts/Get-ServicingBranches.ps1 -Exclude <base branch>
```

The script follows the inter-branch merge chain in `github-merge-flow.jsonc` on `main` and drops branches whose .NET channel is EOL in the [official release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json). `BandShipped: false` marks a band that has not shipped yet, such as the next feature band. Keep it in the plan: it still needs the fix until it branches from a fixed branch. Report any warnings to the user.

Target **every** returned branch directly. Do not rely on inter-branch merge flow to carry the fix forward. Flow PRs can lag, and they reset `eng/common/*`, `global.json`, and the version files to the target branch's versions.

### 3. Classify each branch

For each branch, record one status:

- **Already fixed:** the change is already present. In a sparse clone, `git apply --check --reverse` succeeds for the aggregate source diff (`gh pr diff <number>`, without `--patch`). Use this same aggregate diff for the forward applicability check; obtain the mail patch separately for `git am`.
- **Backport open:** an open PR targets the branch and references the source PR. Check `gh pr list --base <branch> --search "<number>"` and the source PR's earlier `/backport` replies.
- **Not applicable:** the change depends on existing files or code that are absent on the branch. Missing files that the source patch adds are not a reason to skip it; check whether those additions apply. Say why.
- **Needs backport:** none of the above. Record whether `git apply --check` succeeds.

### 4. Confirm the plan

Show the plan in a table, then ask the user to confirm it:

| Branch | Status | Applies cleanly | Action |
|--------|--------|-----------------|--------|

### 5. Request backports

For each confirmed branch, post **one comment per branch**. The workflow reads only the first target in each comment.

```bash
gh pr comment <url> --body "/backport to <branch>"
```

Watch the source PR for the workflow's reply, which links the new PR or reports a conflict. For conflicts, backport manually:

1. In a temporary sparse clone, create `<user>/backport-<number>-<channel>-<band>` (for example, `<user>/backport-57472-10.0-1xx`) from `origin/<branch>`.
2. Apply the patch with `git am -3`.
3. Resolve only unambiguous conflicts. Otherwise, stop and report the conflict.
4. Run `git diff --check`.
5. Compare `git patch-id --stable` against the source change, and explain any differences.
6. Push the branch, then open the PR with `gh pr create --base <branch> --label backport`. Title it `[<branch>] <source title>`, link the source PR, and note any conflict resolution.

### 6. Report

| Branch | Result | Backport PR | Notes |
|--------|--------|-------------|-------|

Also list:

- Skipped branches and why.
- Unresolved conflicts.
- Related PRs that were not backported.
- A reminder that each backport PR still needs CI and approval.
