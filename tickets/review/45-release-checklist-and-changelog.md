description: Review the new change log, the release checklist and the tag-driven release workflow - the last piece of the installer and release work.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: CHANGELOG.md, docs/contributing/release-checklist.md, docs/contributing/README.md, docs/contributing/writing-docs.md, docs/README.md, .github/workflows/release.yml, docs/modernization-plan.md
difficulty: easy
----
# Review: release checklist, change log, release workflow

Three deliverables landed, no code changed, no test added. The last work item of WS9.

## What landed

**`CHANGELOG.md`** (new, repository root). [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) headings, newest first, with an `Unreleased` section at the top and a `4.0.0-preview` section written from the plan's workstreams and the `complete/` ticket record - a handful of lines per area (platform and build, CoreWCF hosting, the catalog store, the devices, the retired clients, the `dataphor` tool, the installer, the documentation move), not a per-ticket or per-commit log.

Its *How to add an entry* heading carries the rule the ticket asked for: **the change log is the short list and the migration notes are the detailed record**, so an entry about a change an application can notice links its migration-notes page instead of describing the change a second time. Every `Changed`/`Removed`/`Added` line that affects an application does link one.

The `4.0.0-preview` heading reads `## [4.0.0-preview] - unreleased`, and the body says the date is filled in at tag time. That is the honest state: nothing has been released, and `Directory.Build.props` says `4.0.0` + `preview` today. **Worth a reviewer's judgement** - the alternative shapes were a dated section (which would claim a release that has not happened) or keeping everything under `Unreleased` (which the workflow's change-log guard could not find a version section in). The checklist's step 4 is what replaces `unreleased` with a date.

**`docs/contributing/release-checklist.md`** (new). Five numbered steps, each a line with its command or its link: decide the version (`Directory.Build.props` is the single source, D7); the checks that are already automated (CI both configurations, the three documentation checks, the installer workflow, the coverage report); the three by-hand passes (installer end to end, node type checklist, samples); the change log and the `planned` sweep over the migration notes; tag, check the artifacts, sign, publish ClickOnce. A closing section says what a redone release does. Linked from `docs/contributing/README.md` (replacing the paragraph that said the checklist was not written yet) and from `docs/README.md`.

`docs/contributing/writing-docs.md` gained a **Change log** paragraph beside the migration-notes convention, and its heading went from "Two conventions that reach outside `docs/`" to "Three".

**`.github/workflows/release.yml`** (new). Tag trigger `v*.*.*` plus `workflow_dispatch`, `windows-latest`, Release only, `permissions: contents: write` and nothing else, the same pinned-by-SHA actions and `global.json` SDK and NuGet cache as `build.yml`, no path filter. Steps: the two guards, the refusal to overwrite a published release, build, the whole test suite, the MSI, `InstallerPackageTest` against the real package with `DATAPHOR_TEST_MSI`, collect the two artifacts, upload them, publish.

## Decisions a reviewer should weigh

- **The full test suite runs in the release workflow**, which the ticket's step list did not name but its "a tag on a commit CI never built" edge case argues for ("builds and tests from the tag itself ... rather than relying on a green run from elsewhere"). It adds about 18 minutes to a release. Reading taken: the claim should be true by construction. Reject it and the step comes out in one piece.
- **Tag shape `v<version>`**, e.g. `v4.0.0-preview`. Nothing in the repository named a tag convention before this, so this invents one; it is stated in the checklist, the workflow trigger and the workflow's own comment.
- **A redone release fails rather than replacing artifacts.** `workflow_dispatch` on a tag that already has a GitHub release throws in the "Refuse to overwrite a published release" step; the fix is a new version, not a new build of the same one. The ticket said failing is the safe answer and this does that.
- **A pre-release is marked, not refused.** A non-empty `VersionSuffix` sets `--prerelease`, which is the branch's current case.
- **Signing is deliberately absent.** The workflow's comment says where a step would go if a certificate ever existed in repository secrets (between the MSI build and the package check, so the test reads the signed package), and that the same certificate signs the ClickOnce manifests.

## How this was verified, and what was not

**The two guards were run locally, all four combinations, against this tree.** The guard step is self-contained PowerShell, so it was extracted and executed under the local Windows PowerShell with `GITHUB_REF_TYPE` and `GITHUB_REF_NAME` set by hand:

| Case | Result |
|---|---|
| No tag (`workflow_dispatch` against a branch) | version `4.0.0-preview`, `tag=` empty, `prerelease=true`, 6,661 characters of notes extracted, "Nothing will be published" |
| Tag `v4.0.0-preview` | agrees with the tree, same notes |
| Tag `v4.0.1` | fails: *Tag v4.0.1 is version '4.0.1', but Directory.Build.props says '4.0.0-preview'* |
| Tag `v4.0.0-preview` against a `CHANGELOG.md` with that section removed | fails: *CHANGELOG.md has no '## \[4.0.0-preview\]' section* |

The extracted notes were read: they start at the 4.0 section's first paragraph and end at its last `Security` bullet, so the section-to-next-heading regex takes the right block and does not run into `Unreleased` above it.

**`.github/workflows/release.yml` parses** as YAML (`yaml.safe_load`), with the twelve steps and `permissions: {contents: write}` as written.

**The documentation checks pass**: `check_size.py` (42 files, 0 over), `check_links.py docs` (4,006 links, 0 errors), `check_notes.py` (247 entries, 0 errors). `CHANGELOG.md` is outside the link checker's root, so its 21 relative links were checked with a one-off script: all resolve.

**`dotnet build Dataphor.slnx`**: 0 errors, 204 pre-existing warnings. No code changed, so no targeted test is owed and none was added - a test over a checklist would be a copy of the checklist, and the guards are in the workflow because that is where they can act.

**The gap, stated plainly: the workflow itself has never executed.** Running it needs a push to GitHub, which is the ticket runner's act and not an agent's, so there was no scratch tag to make and nothing to clean up. What that leaves unproved is everything outside the guard step: the `gh release view` / `gh release create` calls and their flags (`--verify-tag`, `--prerelease`, `--notes-file`), the `DataphorImageDir` lookup and `Compress-Archive` over the install image, and whether the `artifacts/release/` staging folder is where every step expects it. **A reviewer with push access should `workflow_dispatch` it against the branch once** - that is the dry run, it publishes nothing, and it is the cheapest way to turn the reading above into a measurement. The WS9 section of the plan says the same thing in the same words, under *Where gate G4 stands*.

Also not checked, and noted at the publish step in the workflow: whether a GitHub release body resolves relative links. The notes are the change-log section verbatim and its links are repository-relative, which is right for the file read on GitHub. If the first real release shows them dead, the fix is absolute links in `CHANGELOG.md`.

## For the reviewer's own judgement

- **`check_notes.py` is not in CI.** `docs.yml` runs the size and link checks but not the migration-notes shape check, so the checklist tells a person to run it by hand (step 2, and it says why). Adding it to `docs.yml` is one step and would make the "already automated" half of the checklist stronger; it was left out because it is outside this ticket's deliverables and changes a workflow this ticket does not own. Your call whether to land it here or file it.
- The plan's WS9 **Target** bullet still reads as a target ("A release checklist in `docs/contributing/`...") rather than being marked done; the work-item table row is the record, as in every other workstream.

## Plan updates in the diff

- The `release-checklist-and-changelog` row of WS9 is **Done**, with what landed and the "not run yet" statement.
- WS9 gained a **Done when gate G4 holds** paragraph, a paragraph saying which parts of a release are automated and which three are a person's (the end-to-end installer run, signing, the ClickOnce publish), and a **Where gate G4 stands** paragraph: not held, and not holdable by an agent - two of its steps (the installer's end-to-end run and the release workflow itself) have never been run by anybody. The Phase 4 line in the sequencing block is unchanged: no other phase carries a marker, and G4 is not held.
- Gate G3's paragraph in WS6 was **not** touched. The ticket's TODO named G3, but both halves of G3 were already recorded as held by `ui-windows-client-runs` and `ui-dataphoria-port`; the gate this item bears on is G4, and that is where the text went.
- WS1's CI bullet now names `release.yml` as the third workflow and why it is separate; the **Repository layout** status paragraph no longer lists `CHANGELOG.md`, `Dataphor.slnx`, `artifacts/` and the root props files as missing (only `assets/` still is).

## No migration note

Nothing an application, a deployment script or an extension can observe changes: two documents, a change log and a workflow.
