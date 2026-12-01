description: Write down how a release is actually made - what to check, what to bump, what to publish - add a change log, and make a tagged commit produce the installer and the published release automatically.
prereq: installer-test, installer-clickonce-client
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: CHANGELOG.md, docs/contributing/release-checklist.md, docs/contributing/README.md, docs/contributing/writing-docs.md, .github/workflows/release.yml, Directory.Build.props, docs/modernization-plan.md
difficulty: easy
----
# Release checklist, change log, release workflow

The last item of WS9, and the one that makes the rest usable: *"A release checklist in `docs/contributing/` (L8 tests, version bump, change log, artifacts)"*, plus `CHANGELOG.md` and a release workflow in CI. `docs-contributing` of WS8 deliberately left the checklist here, because it needs the installer and the release workflow to describe; its row says so.

Three deliverables.

## 1. `CHANGELOG.md`

At the repository root. [Keep a Changelog](https://keepachangelog.com) headings - Added, Changed, Deprecated, Removed, Fixed, Security - newest version first, with an `Unreleased` section at the top.

The one rule that keeps it worth reading: **the change log is the short list, and `docs/migration-notes.md` is the detailed record.** This repository already keeps, per the project rules, an entry in the migration notes for every change an application, a deployment script or a C# extension can notice, with a `Look for` column naming the literal strings to search for. A change log that restated those would be a second copy that drifts. So an entry here is one line, and where a change affects an application the line **links the migration-notes page** rather than explaining the change again. Put that rule in the file itself, under a short "How to add an entry" heading, so that the next person writing one does not have to guess.

The 4.0 section is written from what has actually landed: the workstreams of `docs/modernization-plan.md` and the `complete/` ticket record are the sources, and the honest shape is a handful of lines per area - .NET 10 and the SDK build; CoreWCF replacing WCF; the retired clients and devices; the new `dataphor` command-line tool; the new installer; the documentation move - not a per-ticket log. Do not try to reconstruct a per-commit history; git has one.

Keep it short. A reviewer should be able to read the 4.0 section in two minutes and know what changed.

## 2. `docs/contributing/release-checklist.md`

A checklist a person works through in order, each step one line with the command or the link, no prose paragraphs. It names, rather than restates, the things that already have their own documents.

The steps, in order:

- **Decide the version.** `VersionPrefix` and `VersionSuffix` in `Directory.Build.props` are the single source (decision D7: one version for every assembly, set there and nowhere else). A real release drops `VersionSuffix`; the build number comes from the build (`-p:DataphorBuildNumber=<n>`), and the `NOTE` in that file says why a build number matters to the installer.
- **CI is green** on the commit being released - both configurations, the whole suite. `gh run list --branch <branch>` is how to check; the project rules make the full suite CI's job and not an agent's, and a release is the one time somebody looks at the result deliberately.
- **The documentation checks pass**: `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py`, and the link check (`.github/workflows/docs.yml` runs it).
- **The coverage report is current** (`docs/coverage-report.md`) and nothing in it has gone backwards without a reason recorded.
- **The by-hand checks have been done for this release**, each a link rather than a copy: the installer's end-to-end run (`tools/installer-test/README.md`), the user-interface element checklist (`docs/contributing/node-type-checklist.md`), the samples (`docs/contributing/running-the-samples.md`).
- **The change log's `Unreleased` section is emptied into a version section**, dated, and every entry that affects an application has its migration-notes entry.
- **The migration notes carry no `planned` entry for something this release ships.** That column is the mechanism, and a stale `planned` is a promise the release breaks.
- **Tag and push.** The tag drives the release workflow below.
- **Check the artifacts** the workflow produced, and the release notes it published.
- **Publish the ClickOnce deployment**, signed, by `installer/clickonce/README.md` - deliberately not in the workflow, because it needs the site's certificate and its deployment URL, neither of which belongs in this repository.

Link it from `docs/contributing/README.md`.

## 3. `.github/workflows/release.yml`

A workflow of its own, not a job in `build.yml`. Three reasons: it triggers on a tag rather than on a push to a branch, it needs `contents: write` where `build.yml` is deliberately read-only (`build.yml`'s own comment says the repository is public and pull requests from forks run with a read-only token and no secrets - keep that true, and never use `pull_request_target` in either), and a release is not something a branch push should be able to cause.

- Trigger: `push` on tags matching the version tag pattern, plus `workflow_dispatch` so a release can be dry-run.
- `windows-latest`, Release only. Same pinned-by-SHA actions, same `global.json` SDK, same NuGet cache as `build.yml`.
- `dotnet build Dataphor.slnx -c Release -p:DataphorBuildNumber=<n>`; then the installer (`installer/msi/Dataphor.Installer.wixproj`); then `dotnet test tests/DAE.Server.Tests -c Release --filter InstallerPackageTest` with `DATAPHOR_TEST_MSI` set, which is the gate that stops a broken package being published.
- Artifacts: the MSI, and a zip of the install image (`artifacts/image/release/`) for a site that wants the files without an installer.
- Create the GitHub release with the matching section of `CHANGELOG.md` as its notes, and attach both artifacts.
- `permissions: contents: write`, and nothing else.

Signing the MSI is not in this workflow: this repository has no code-signing certificate and must not acquire one (it is public). The checklist says a site signs the MSI and the ClickOnce manifests with its own, and the workflow's comment says where a signing step would go if a certificate ever exists in repository secrets.

## Edge cases & interactions

- **A tag that does not match `Directory.Build.props`.** Releasing `v4.0.1` from a tree whose `VersionPrefix` is `4.0.0` would produce artifacts whose assemblies disagree with the release. The workflow must fail on that mismatch, loudly, rather than publish it - compare the tag with `VersionPrefix`/`VersionSuffix` as its first step.
- **A tag on a commit CI never built.** The workflow builds and tests from the tag itself, so this is covered by construction; say so rather than relying on a green run from elsewhere.
- **Re-running a release.** `workflow_dispatch` on an existing tag must not silently replace published artifacts. Decide and state what it does; failing on an existing release is the safe answer.
- **A pre-release tag.** `4.0.0-preview` is what `Directory.Build.props` says today. Mark such a release as a pre-release in GitHub rather than refusing it; the current state of this branch is exactly that case.
- **The change log and `Unreleased`.** If `Unreleased` is not empty at tag time the release notes would be wrong. The checklist has the step; the workflow should check that the tag's version has a section in `CHANGELOG.md` and fail if it does not.
- **A fork.** Nothing in the release workflow may run for a fork or a pull request; the tag trigger already prevents it, and the `contents: write` permission makes it worth checking deliberately.
- **`build.yml`'s path filter.** It ignores `docs/**` and `tickets/**`; the release workflow must not inherit that thinking - a tag releases whatever is in the tree.

## How it is verified

- `workflow_dispatch` the release workflow against the current branch without a tag, or against a scratch pre-release tag, and confirm it builds, tests, produces both artifacts and composes the notes - then delete the scratch release and tag. Record what was run; a release workflow nobody has ever run is not a release workflow.
- The version-mismatch and missing-changelog-section guards fail when they should: try each once.
- `python tools/docs-size-check/check_size.py` and the link check after writing the documents.
- No automated test, and no code is touched: the deliverables are two documents and a workflow, and a test over a checklist would be a copy of the checklist. The guards above are in the workflow because that is where they can act.

## TODO

- Write `CHANGELOG.md`: the `Unreleased` section, the 4.0 section from the plan and the completed-ticket record, and the "How to add an entry" rule that keeps it from duplicating the migration notes.
- Write `docs/contributing/release-checklist.md` and link it from `docs/contributing/README.md`; add a line to `docs/contributing/writing-docs.md` pointing at the change-log rule so that the two conventions are found together.
- Write `.github/workflows/release.yml`, with the two guards and the pinned actions.
- Run the workflow once by hand; verify the guards; clean up whatever the trial produced.
- Mark the `release-checklist-and-changelog` row of the WS9 table **Done**, and say in the WS9 section which parts of a release are automated and which are a person's (the end-to-end installer run, signing, the ClickOnce publish).
- Check whether gate G3's paragraph and the Phase 4 line in `docs/modernization-plan.md` can now be marked held; if WS9 is complete with this item, say so there, and say what is left if it is not.
- No migration note: nothing an application or an extension can observe changes here.
