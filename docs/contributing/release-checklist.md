# Release checklist

Work through this in order. Each step is one line with the command or the link; the things that have their own document are named rather than restated here, because a procedure copied twice goes stale in one of the two places.

Three steps need a person and cannot be automated, and they are marked **by hand**: the end-to-end installer run (it installs a product and registers a service on a real machine), signing (this repository has no code-signing certificate and must not acquire one — it is public), and the ClickOnce publish (it needs the site's certificate and its deployment URL). Everything else is a command or a check.

## 1. Decide the version

- [ ] `VersionPrefix` and `VersionSuffix` in [`Directory.Build.props`](../../Directory.Build.props) are the only place a version is set — one version for every assembly (plan decision D7). Set them there and nowhere else.
- [ ] A real release drops `VersionSuffix`; a preview keeps it (`4.0.0` + `preview` is what the branch says today, and releases as `4.0.0-preview`).
- [ ] The build number is not in the file: it comes from the build, `-p:DataphorBuildNumber=<n>`. The `NOTE` beside `DataphorBuildNumber` says why it matters to an installer upgrade — without it every build has file version `4.0.0.0` and Windows Installer will not replace a file of equal version.
- [ ] **The .NET maintenance release the product installs is a second version to decide**, and this step is the only thing that notices. `DataphorDotnetVersion` in [`Directory.Build.targets`](../../Directory.Build.targets) names it; the product is published self-contained, so that release is what every installation carries and what [`THIRD-PARTY-NOTICES.txt`](../../THIRD-PARTY-NOTICES.txt) discloses. Compare it with the newest `10.0.x` release of `Microsoft.NETCore.App.Runtime.win-x64` on nuget.org and raise it unless there is a reason not to. Nothing in a build checks that — a build has no network — and the notices check cannot either: it is quiet precisely because the version is pinned. Raising it changes which components ship, so bring the notice into line in the same commit — `python tools/notices-check/check_notices.py --pinned` says which entries, and the `Hygiene` workflow fails the push without it — and run the *Third-party notices* step below; [the .NET runtime the product installs](../architecture/third-party-code/shipped-dotnet-runtime.md) says why it is pinned at all.

## 2. Check what is already automated

- [ ] CI is green on the commit being released, in **both** configurations and over the whole suite: `gh run list --branch <branch>`. Agents run targeted tests, so the full run is CI's — and a release is the one time somebody reads the result deliberately.
- [ ] The documentation checks pass:
  ```
  python tools/docs-size-check/check_size.py
  python tools/docs-migration-notes/check_notes.py
  python tools/docs-link-check/check_links.py docs
  python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
  python tools/docs-d4-check/check_quotes.py
  ```
  All five also run in [`.github/workflows/docs.yml`](../../.github/workflows/docs.yml) on every push that touches `docs/`, so this step is confirming a green run rather than finding something new — the commands are here because running them locally is quicker than reading the log.
- [ ] The installer workflow is green: it builds the MSI, runs `InstallerPackageTest` against the real package, and checks that every link in the installed documentation resolves inside what is installed ([`.github/workflows/installer.yml`](../../.github/workflows/installer.yml)).
- [ ] That workflow's *Third-party notices* step passed for this build. It is the check that [`THIRD-PARTY-NOTICES.txt`](../../THIRD-PARTY-NOTICES.txt) still describes what is actually shipped, and the product installs that file — so a release whose notice has gone stale is a release that misstates other people's licence terms. A local run against a built image is `python tools/notices-check/check_notices.py artifacts/image/release`.
- [ ] [The coverage report](../coverage-report.md) is current, and nothing in it has gone backwards without a reason recorded in the report itself.

## 3. The checks that need a person

- [ ] **By hand:** the installer's end-to-end run — install, upgrade, repair, uninstall, data preserved — per [`tools/installer-test/README.md`](../../tools/installer-test/README.md), on a machine you are willing to throw away, and the result recorded under *First runs* on that page.
- [ ] **By hand:** the user-interface elements, per [the node type checklist](node-type-checklist.md). Every shipped node type has a row; nothing may be blank.
- [ ] **By hand:** the samples, per [running the samples](running-the-samples.md) — a form on screen, an edit saved, the row read back.

## 4. The change log, the migration notes and the front page

- [ ] [`CHANGELOG.md`](../../CHANGELOG.md): move the `Unreleased` section's entries into a version section headed `## [<version>] - <YYYY-MM-DD>`, and leave a fresh empty `Unreleased` above it. The release workflow fails if the tag's version has no section here.
- [ ] Every entry that affects an application links its migration-notes page rather than explaining the change — the rule is in the change log's own *How to add an entry*.
- [ ] Read the change log's section for this version as GitHub renders it. Nothing gates the links in `CHANGELOG.md` — the link checker scans `docs/` only — and that section becomes the body of the published release.
- [ ] [The migration notes](../migration-notes.md) carry no entry still marked `planned` for something this release ships. That column is the mechanism, and a stale `planned` is a promise the release breaks:
  ```
  grep -rn "| planned" docs/migration-notes.md docs/migration-notes/
  ```
- [ ] The [repository README](../../README.md)'s *Status* section is still true. It is the first thing a visitor reads, nothing checks it, and each of its claims has gone stale at least once. Check the bullets that cite a page against that page — [the node type checklist](node-type-checklist.md) for the user-interface one. The script figures are read off the test manifest rather than measured by a run: the first command below gives the total and the state of each script, the second how many of those scripts the 3.1 repository shipped, the rest being written for this port. Re-date the figures to this release — and if the two counts no longer fit the sentence's split, a script has been deleted and the bullet needs rewriting rather than re-dating.
  ```
  python -c "import json,collections;m=json.load(open('tests/DAE.Server.Tests/coverage-manifest.json'));print(len(m),collections.Counter(e['status'] for e in m))"
  git ls-tree -r --name-only origin/master | grep -c Coverage.Scripts/Documents
  ```

## 5. Tag and publish

- [ ] Tag the commit `v<version>` — `v4.0.0`, `v4.0.0-preview` — and push the tag. That is what starts [`.github/workflows/release.yml`](../../.github/workflows/release.yml), which builds and tests from the tag itself, so it never publishes something CI has not just built.
- [ ] Check what the workflow produced: the MSI and the install-image zip attached to the release, and the release notes composed from the change log's section. A tag whose version disagrees with `Directory.Build.props`, or that has no change-log section, fails the workflow before it builds anything.
- [ ] A pre-release version (one with a `VersionSuffix`) is marked as a pre-release on GitHub by the workflow. Check that it is.
- [ ] **By hand:** sign the MSI with the site's own code-signing certificate. The workflow does not, and the comment where a signing step would go says why.
- [ ] **By hand:** publish the ClickOnce deployment, signed, per [`installer/clickonce/README.md`](../../installer/clickonce/README.md) and the operator-facing [deploying the Windows client](../users-guide/deploying-the-windows-client.md). Changing the certificate orphans existing installations, so this is the same certificate as last time or a deliberate decision.

## If the release has to be redone

A release is not replaced in place. `workflow_dispatch` on a tag that already has a published GitHub release **fails** rather than overwriting its artifacts: an installed client and a downloaded MSI are already out there, and silently swapping what a version means is worse than a second version number. Fix what was wrong, bump the version, and tag again.

`workflow_dispatch` against a branch with no tag is the dry run: it builds, tests and composes the notes, and publishes nothing.
