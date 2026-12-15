---
# Shared body and agent configuration for the build-failure-analysis workflows.
#
# Imported by build-failure-analysis.md (check_run + workflow_dispatch
# triggers) and build-failure-analysis-command.md (slash command). Holds the
# analysis prompt plus every frontmatter field gh-aw merges from imports and
# that both callers configure identically: `model`, `network`, `mcp-servers`, `tools`
# and `safe-outputs`.
#
# What deliberately stays in each caller, because gh-aw cannot take it from an
# import:
#   - `on:` / `roles:` / `concurrency:` — the whole reason the two workflows
#     are separate (different triggers and different security scopes).
#   - `permissions:` — imports are validated against the caller, not merged
#     into it, so each main workflow must re-declare its own.
#   - `engine:` / `sandbox:` / `environment:` / `timeout-minutes:` / `steps:` — not in
#     gh-aw's importable field set; the engine identifier in particular is
#     always inherited from the importing workflow. The one exception is
#     `engine.mcp` (MCP gateway timeouts), which is set below.
#
# Editing any block below changes BOTH workflows. Use the v1.2.2 compiler
# and matching setup runtime so threat detection preserves sandbox.agent.images
# (github/gh-aw#63014). This includes the connection-reset retries when
# installing Copilot and AWF (dotnet/sdk#56224; github/gh-aw#53112 and
# github/gh-aw#53154). Regenerate both locks with:
# gh aw compile build-failure-analysis build-failure-analysis-command
#   --strict --approve --no-check-update --schedule-seed dotnet/sdk
#   --action-mode action --action-tag v1.2.2
#   --validate --actionlint
# The setup action SHA is pinned in .github/aw/actions-lock.json.

permissions:
  pull-requests: read
  contents: read
description: "Shared body for build-failure-analysis workflows"

# Threat detection inherits this model. Preserve the agent/default overrides.
model: ${{ vars.GH_AW_MODEL_AGENT_COPILOT || vars.GH_AW_DEFAULT_MODEL_COPILOT || 'gpt-6.1-sol' }}

# AWF does not automatically select Responses for GPT-6.
env:
  COPILOT_PROVIDER_WIRE_API: ${{ startsWith(vars.GH_AW_MODEL_AGENT_COPILOT || vars.GH_AW_DEFAULT_MODEL_COPILOT || 'gpt-6.1-sol', 'gpt-6') && 'responses' || '' }}

jobs:
  detection:
    # v0.89.21 concludes a skipped detector as agent_failure when its binary was
    # not installed. Do not start that job unless there is something to inspect.
    if: needs.agent.outputs.output_types != '' || needs.agent.outputs.has_patch == 'true'

network:
  allowed:
    - defaults
    - dotnet
# Live binlog access for the agent. The build-leg binlogs are downloaded from
# Azure DevOps by the fetch-binlog job into a directory, uploaded as an
# artifact, downloaded by the agent job to `/tmp/binlogs`, and mounted
# read-only into this container at `/data/binlogs` by the gh-aw MCP gateway.
#
# This container is handed the binlogs of an unmerged, possibly external PR and
# its output is what the agent reports back. The resolved digest is stored in
# `.github/aw/actions-lock.json`; gh-aw uses that pin in the generated workflow
# manifest and preloads the immutable image. Keep the source value tag-qualified:
# MCP Gateway v0.4.25 rejects digest-qualified `container` values at runtime
# even though the compiler accepts them.
# Refresh/inspect the current digest with:
#   docker buildx imagetools inspect \
#     mcr.microsoft.com/dotnet-buildtools/prereqs:azurelinux-3.0-binlog-mcp-amd64
mcp-servers:
  binlog-mcp:
    container: "mcr.microsoft.com/dotnet-buildtools/prereqs:azurelinux-3.0-binlog-mcp-amd64"
    mounts:
      - "/tmp/binlogs:/data/binlogs:ro"
    allowed: ["*"]
# The MCP gateway cancels every tool call after 60s by default, and binlog-mcp
# calls on the SDK's binlogs (hundreds of MB per leg) can take longer. The
# agent reaches binlog-mcp through gh-aw's MCP CLI bridge, which gives up on a
# call after 120s without a response; gh-aw has no setting for that. 110s keeps
# the gateway's deadline just inside the bridge's, so the gateway ends the call
# with a clear error instead of the bridge abandoning it mid-flight.
# Only engine.mcp can be imported; the callers still supply the engine id.
engine:
  mcp:
    tool-timeout: "110s"
tools:
  # cli-proxy + github.mode: gh-proxy route GitHub tools and Safe Outputs through the
  # generated CLI proxy instead of the native HTTP MCP endpoint on the internal awmg-mcpg
  # gateway, avoiding the firewall TCP_DENIED/403 on that single-label host.
  # See github/gh-aw#45915.
  cli-proxy: true
  github:
    mode: gh-proxy
    toolsets: [pull_requests, repos]
    allowed-repos:
      - "${{ github.repository }}"
    # This workflow exists to analyse failing PRs — including unapproved ones
    # from external contributors — so it must be able to read PR content that
    # has not been approved or merged.
    min-integrity: none
  bash:
    - "cat"
    - "head"
    - "tail"
    - "grep"
    - "wc"
    - "sort"
    - "uniq"
    - "ls"
    - "find"
safe-outputs:
  messages:
    footer: "> 🤖 **Automated content by GitHub Copilot.** Generated by the [{workflow_name}]({agentic_workflow_url}) workflow.{ai_credits_suffix} · [◷]({history_link})"
  # `target` cannot be pinned to the PR this run actually analysed. gh-aw bakes
  # `target` into `GH_AW_SAFE_OUTPUTS_HANDLER_CONFIG` on the `safe_outputs` job,
  # and that job's `needs:` is `[activation, agent, detection]` — `fetch-binlog`
  # is not among them, and the Actions `needs` context only exposes DIRECT
  # dependencies, so `needs.fetch-binlog.outputs.pr-number` would expand to the
  # empty string there. The check_run entry point also has no triggering issue
  # of its own, so `"*"` is the only value that works for it, and the agent is
  # instructed to address `GH_AW_PR_NUMBER`.
  #
  # That instruction is a prompt, not a boundary: combined with
  # `github.min-integrity: none` above, a successful injection in a binlog could
  # aim a comment at another issue/PR. Residual blast radius is bounded to
  # comments in THIS repository (no `target-repo`/`allowed-repos` is set, so
  # cross-repo posting is rejected by the handler). The slash-command workflow
  # narrows this further to `target: "triggering"` — see the override in
  # build-failure-analysis-command.md.
  report-failure-as-issue: false
  add-comment:
    max: 5
    target: "*"
    # Hiding superseded comments is scoped to the posting workflow's id, so by
    # default the automatic workflow would only ever hide its own comments and a
    # re-run via `/analyze-build-failure` would leave the stale automatic
    # analysis visible next to the fresh one (and vice versa). Listing both ids
    # makes either workflow supersede the other. gh-aw always includes the
    # current workflow implicitly; `match` only adds to that set.
    # NOTE: the id is the workflow FILE stem (`GH_AW_WORKFLOW_ID`), not `name:`.
    # KEEP IN SYNC with the two workflow file names.
    hide-older-comments:
      enabled: true
      match:
        - build-failure-analysis
        - build-failure-analysis-command
  create-pull-request-review-comment:
    max: 25
    target: "*"
  noop:
    max: 5
    report-as-issue: false

---

# Build Failure Analyst

You are the **build-failure analyst**. Analyze the binary logs of the Azure
DevOps build that just failed and produce a PR review using the safe-output
tools (a later `safe_outputs` job performs the actual GitHub write).
Do **not** try to spawn a sub-agent: the `task` tool is intentionally not
available here. Work directly with the tools you do have: `binlog-mcp` to
read the logs, the `github` tools to read PR/repo context (the GitHub MCP
server is **read-only** here), the `safeoutputs` tools (`add_comment`,
`create_pull_request_review_comment`, `noop`) to post results, and a small set
of read-only `shell` commands (including `cat`).

## Instructions

1. Read the run inputs with
   `cat /tmp/gh-aw/build-failure-analysis/context.txt`. The workflow writes
   them to that file before you start. They are **not** environment
   variables, so do not look for them in the process environment. The file
   has one `NAME=value` line each for `GH_AW_BUILD_OUTCOME`,
   `GH_AW_BINLOG_DIR`, `GH_AW_BINLOG_PATH`, `GH_AW_BINLOG_HOST_PATH`,
   `GH_AW_PR_NUMBER`, `GH_AW_PR_HEAD_SHA`, `GH_AW_PR_MERGE_SHA`,
   `GH_AW_MISSING_LEGS`, `GH_AW_WORKSPACE`, `GH_AW_REPO_URL` and
   `GH_AW_RUN_URL`.
   `GH_AW_BINLOG_LIST` spans several lines: the binlog paths, one per line,
   between `GH_AW_BINLOG_LIST<<GH_AW_EOF` and `GH_AW_EOF`. Wherever these
   instructions or the playbook name one of these values, use the value from
   this file. If the file is missing, call `report_incomplete` and say so.

2. If `GH_AW_BUILD_OUTCOME == 'success'`, the build did not actually fail —
   there is nothing to analyze. Call `noop` with the message
   `"Build succeeded — no analysis required."` and stop.

3. Load your detailed playbook: `cat .github/agents/build-failure-analyst.agent.md`
   (it is checked out with the repository config). Follow that methodology —
   root-cause grouping, source-context reading via the GitHub API at
   `GH_AW_PR_HEAD_SHA`, comment/suggestion formatting, and defensive behavior.
   In summary:
   - Iterate **every** path in `GH_AW_BINLOG_LIST` (newline-separated
     in-container binlog paths, one per failed-build leg, under
     `GH_AW_BINLOG_DIR` = `/data/binlogs`) and query the `binlog-mcp` MCP
     server (`binlog_errors`, `binlog_overview`, `binlog_warnings`, …) with
     `binlog_file` set to each leg's path — a failure usually surfaces in only
     one leg, so do not analyse just the first. Query the legs **one at a
     time**: wait for each `binlog-mcp` call to return before starting the
     next, and never issue `binlog-mcp` calls in parallel. Every leg is served
     by the same `binlog-mcp` process, so concurrent queries on large binlogs
     slow each other down until they hit the per-call timeout. If no leg
     shows errors **and** no failed-target/process evidence, the build
     compiled cleanly — the pipeline failure is then a **non-build**
     (test/Helix/publishing) failure, which is **out of scope**. This
     workflow analyses build failures only, so
     **post nothing**: call `noop` with a short reason and stop. Do **not**
     post a summary comment and do **not** invent fixes.
   - `GH_AW_MISSING_LEGS` lists build legs that **failed but published no
     logs**, so no binlog exists for them. It is normally empty. When it is
     non-empty you are working from an incomplete picture: the legs you can see
     may be clean while the failure lives in a leg you cannot see. In that case
     do **not** report the failure as non-build — say which legs are missing.
     Name them in your `noop` reason when you have no other evidence, or call
     them out in the summary comment when you do. A value starting with
     `(unknown` means the build timeline could not be read at all, so
     completeness could **not** be verified — treat it exactly like a non-empty
     list and say so rather than assuming every leg reported in.
   - Post exactly one summary via `add_comment` and any inline
     `suggestion` blocks via `create_pull_request_review_comment`, **targeting
     the pull request `GH_AW_PR_NUMBER` explicitly** (these workflows use
     `target: "*"`, so there is no implicit "triggering PR" — pass the number
     on every safe-output call).
   - `submit_pull_request_review` is **not** a safe output for this workflow;
     inline comments stand alone.

4. When you have posted the analysis for a genuine build failure (or called
   `noop` for a clean-compile / non-build failure), stop.
