# .NET SDK 11 release notes

Each SDK version has a separate Markdown changelog, named `<version>.md`.
For example, `11.0.200.md`, `11.0.201.md`, and `11.0.202.md` each describe one release.
Browse the [version files in this directory](.).
Each major version has its own directory.

## Format

Follow [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
Use `Added`, `Changed`, `Deprecated`, `Removed`, `Fixed`, and `Security` sections as applicable.
Omit empty sections.

Use `####` headings such as `Build and publish` or `Hot Reload` to group related entries within long sections.
Leave short sections without subheadings.

### Metadata and review notes

Start each version file with YAML front matter in JSON syntax.
Use one JSON object between `---` lines so the discovery app can read it without a YAML package.

```yaml
---
{
  "version": "11.0.201",
  "status": "unreleased",
  "branch": "release/11.0.2xx",
  "range_base": "v11.0.200",
  "last_reviewed": "YYYY-MM-DD",
  "last_reviewed_commit": "<full SHA of the last commit reviewed>",
  "release_date": null,
  "release_tag": null
}
---
```

Update `last_reviewed` and `last_reviewed_commit` each time you review new commits.
The next review starts at `last_reviewed_commit`.

Put reviewer-facing notes, such as the exact range, exclusions, and follow-up work, in an HTML comment
(`<!-- ... -->`) after the title so they do not render.
Keep the rendered content limited to the changelog itself.

### Releasing a version

While a version is in development, collect its entries under `## [Unreleased]`.
At release, replace that heading with the version and actual release date:

```markdown
## [11.0.200] - YYYY-MM-DD
```

Use the confirmed release date in ISO 8601 format, not a planned date.
Complete the review through the release tag before finalizing the changelog.
Link the heading to the verified source comparison or release tag.
Set `status`, `release_date`, and `release_tag` in the front matter.
Keep earlier release files intact when adding a new release.

## Daily updates

The [daily dispatcher](../../../../.github/workflows/sdk-release-notes.yml) runs at 08:37 UTC and supports manual runs.
It invokes the [agentic worker](../../../../.github/workflows/sdk-release-notes-update.md) once for each live version.
The [C# discovery app](../../../../.github/scripts/DiscoverSdkReleaseNotes.cs) starts with SDK version 11.0.200 and includes later versions.
It uses the .NET SDK version in [`global.json`](../../../../global.json) and has no package references.
It scans existing `docs/release notes/sdk/<major>/<version>.md` files for `"status": "unreleased"` in their front matter.
The front-matter `version` must match the filename and major directory.
Malformed metadata fails discovery instead of silently excluding a release.
No separate version list is required.

Discovery also reads `eng/Versions.props` on canonical branches such as `release/11.0.2xx`.
It reads each file at an immutable branch-head SHA, without evaluating MSBuild.
The literal version properties identify the current SDK version, including its servicing patch.
Preview and RC branch suffixes are excluded.
When no changelog exists for an unpublished version, the worker creates its first draft automatically.
No placeholder file, directory, or index edit is required.
Versions with stable SDK tags or a `released` status are not recreated.
Discovery does not infer a future patch when branch metadata still identifies an already-published version.

New feature-band drafts compare against the numerically preceding canonical release branch.
New servicing drafts require the exact previous stable SDK tag as their baseline.
Missing baselines produce a warning and postpone that new draft without blocking updates for other versions.
Malformed or inconsistent version properties fail discovery instead of producing a guessed version.
The worker reviews the complete initial range before creating the first review cursor.

You can also create an unreleased changelog with valid review metadata to select a version explicitly.
Setting `status` to `released` stops daily updates for that version.
For a manually created servicing draft, use the previous release tag as `range_base`.
Before the first review, set `last_reviewed_commit` to that tag's commit SHA.

The worker reviews commits after `last_reviewed_commit` and proposes one draft PR against `main`.
It changes only that version's changelog.
It preserves logical groups, issue and PR links, and contributor credits.
It advances the review cursor only after reviewing the complete range.
New commits without notable changes produce a cursor update with hidden review notes.
An existing draft with no new commits produces no PR.
Once its stable SDK tag exists, the worker reviews only through that tag, excluding changes for the next servicing version.
Release finalization remains a maintainer action.

If an automation PR is open for the version, the worker appends commits to that PR.
It resumes from the PR's review cursor and preserves existing entries and human edits.
It creates a new PR only when no matching open PR exists.
Ambiguous matches, unrelated file changes, or concurrent PR updates stop publication instead of overwriting changes.
No workflow merges PRs or declares a version released.
Runs require the existing `copilot-pat-pool` environment and inference secrets.
Repository settings must permit GitHub Actions to create pull requests.
The schedule becomes active after these workflows are merged into `main`.

## Release ranges

For **11.0.200**, review the entire development history of
[`release/11.0.2xx`](https://github.com/dotnet/sdk/tree/release/11.0.2xx)
through the planned February release.
Include changes from previews, backports, branch merges, and source updates.
Do not limit this feature-band changelog to the final month's changes.
Record the reviewed range in the front matter and review notes.
Continue reviewing new commits until the release cutoff, then record the final release tag.

For **monthly servicing releases**, compare the previous released SDK tag with the current released SDK tag.
For example, review `v11.0.200..v11.0.201` for `11.0.201.md`, then `v11.0.201..v11.0.202` for `11.0.202.md`.
Verify that both tags exist and identify the intended releases.
Before the current tag exists, set `range_base` to the previous tag, record `last_reviewed_commit`, and keep `status` at `unreleased`.

## Entries and attribution

Describe notable user-visible changes, not individual commits.
Explain the effect on SDK users and identify relevant commands, properties, or diagnostics.
Call out compatibility changes and any action users must take.
Do not copy raw commit logs, internal engineering notes, or routine dependency-update lists.

For each entry:

- Link the relevant issue or issues when available.
- Link the implementing PR and any relevant release backport or source-update PR.
- Thank the contributors with links to their GitHub profiles.
- For automated backports, check the original PR and credit its contributors rather than only the automation account.

Verify behavior and attribution against the PRs and merged source.
Combine related PRs into one entry when they deliver the same change.
Do not claim that a change shipped merely because it merged into a development branch.
