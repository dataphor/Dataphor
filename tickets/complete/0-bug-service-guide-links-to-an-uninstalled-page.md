description: A page in the installed user documentation linked to a page the installer does not ship. That sentence is fixed, and a new check now catches the next one straight from the source tree, before anything is built.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: docs/users-guide/dataphor-service.md, installer/image/installed-docs.txt, installer/image/InstallImage.csproj, tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, .github/workflows/docs.yml, AGENTS.md, docs/contributing/writing-docs.md, docs/modernization-plan.md
----
# Complete: the service guide links to a page the installer does not ship

Both halves landed in `ticket(implement): bug-service-guide-links-to-an-uninstalled-page`: the dead link is gone, and the rule it broke is now checkable from the source tree. The review pass found no defect in the code or the build, and five documentation gaps around it, all fixed in the pass.

## What was done

**The sentence.** `docs/users-guide/dataphor-service.md:261` (the `Money` paragraph) names the migration-notes page in prose with its path in a code span and no link, the pattern `docs/users-guide/installing-dataphor.md:94` and `docs/reference/call-level-interface.md:7` already use.

**One definition of what the installer ships.** `installer/image/installed-docs.txt` is new: four folder entries (`users-guide/`, `developers-guide/`, `reference/`, `images/`) and two file entries (`glossary.md`, `bibliography.md`), as paths under `docs/`. Two readers, no copy:

- `installer/image/InstallImage.csproj` reads it in a new target, `_DataphorReadInstalledDocsList`, which `_DataphorComputeImage` depends on; the two static `ItemGroup`s that held the lists are gone. A file entry carries its own path under `docs/` as `DataphorImageDocPath`, so an entry in a subfolder would be installed where the list says rather than flattened. Both entries are at the `docs/` root today, so no installed path changes.
- `tools/docs-link-check/check_links.py` reads it through a new `--installed-set FILE` option: a link from a page inside the set to a target outside it is an error, a page outside the set is checked exactly as before, and a listed path that does not exist is an error reported against the list file and its line.

**Wired into the workflow a documentation change already runs.** `.github/workflows/docs.yml`'s *Documentation links* step passes `--installed-set`, and the list file is in both `paths:` filters so editing it re-runs the check that reads it. The `Installer` workflow is untouched: over a built image, a link leaving the set already is a missing file. That workflow filters only `tickets/**`, so a change to the list re-runs the image build too - checked, not assumed.

**The guard was demonstrated against the real defect**, not only against its own fixture: run at `4b73a545` with the dead link still present it reported exactly one error, at the line the ticket named.

## Validation

Build and checks, all run after the review's own edits:

```
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt   # 557 files, 4199 links, 0 errors
python -m unittest discover -s tools/docs-link-check                                                  # 19 tests, OK
python tools/docs-size-check/check_size.py                                                            # 49 files, 0 over
python tools/docs-migration-notes/check_notes.py                                                      # 291 entries, 0 errors
dotnet msbuild installer/image/InstallImage.csproj -t:_DataphorReadInstalledDocsList -getItem:...      # the 4 folders and 2 files, exit 0
dotnet build installer/image/InstallImage.csproj -c Release                                            # 0 errors, 220 pre-existing warnings, 58 s
python tools/docs-link-check/check_links.py artifacts/image/release/docs                               # 494 files, 3664 links, 0 errors
```

Over the built image: 590 files under `docs\`, the top level exactly `README.md`, `bibliography.md`, `glossary.md`, `developers-guide`, `images`, `reference`, `users-guide`, and no `installed-docs.txt` anywhere in the image. The handoff's figures all reproduced.

Both guard paths were exercised with temporary list files, leaving the tracked one alone: a list of nothing but comments exits 2 with `names no folder or file`; a list naming a renamed folder and a missing file reports both against the list file's line numbers, and - the point of the guard - shrinking the set that way turned the rest of the run loudly red (117 errors) rather than quiet.

The MSBuild side's `<Error>` for an emptied list was read but not executed: the target reads a hardcoded path, so firing it means mutating the tracked list, and the condition is a two-item emptiness test.

## Review findings

**Code, build and tests: no defects found.** Checked by reading and by running: the set-membership test against folder prefixes (`os.path.commonpath` compares a sibling like `users-guide-extra` correctly, and both sides of every comparison come from the disk's own letter case, so the equality holds); a fragment-only link, a link to a shipped folder itself, and the `--pending` interaction (the earlier, better finding wins, which is what the comment claims); resource handling, the error path to exit 2, and the per-link cost (four prefix tests over 4,199 links). The three new tests each pin a branch of the new rule and none restates the implementation; nothing was cut and nothing needed adding, since no defect was found and the contracts are covered.

**Documentation - five gaps, all fixed in this pass.** The implement stage updated the agent-facing `AGENTS.md` and the tool's own README and missed the pages a human author actually reads:

- `docs/contributing/writing-docs.md` is the authoring guide, and it never stated the new rule, told authors to run the link check *without* `--installed-set` (a green local run against a red CI, for exactly the rule that was just added), and hand-enumerated the installed folders a fourth time. It now carries the command CI runs, a section *What the installer ships is a smaller set, and a stricter one* with the rule and the remedy, and a pointer to the list file instead of its own copy of it.
- The remedy for the new error lived only in a comment inside `installer/image/InstallImage.csproj`, which no documentation author opens. It is now in that authoring guide and in one clause of the `AGENTS.md` bullet - the two offending pages were both written by agent stages reading `AGENTS.md`.
- `docs/modernization-plan.md:678` still said `InstallImage.csproj` "takes" the four folders; the project file no longer names them. Repointed at the list file; the surrounding claim is unchanged and still true.
- The parked NOTE in `installed-docs.txt` said listing `docs/README.md` would produce 44 errors. Measured by listing it: **53**, all 53 on that page. Corrected, with the date and the note that the figure grows with the project's own documents.
- The same NOTE called the shipped index "one short page of six links, all of them into the set". It is five links into the set plus the repository's address as its one external link - which is the one thing on the page that is deliberately *not* into the set. Corrected.

**Tripwire recorded (1).** Neither check looks at an external link, so the remedy the csproj comment warns against - an absolute `https://github.com/...` URL - still passes both. That is how the ten URLs `installer-msi` wrote went unreported. There are none in the shipped set today (measured 2026-12-09: no `github.com` in any of the 493 pages the list names), and closing it off means teaching a general-purpose link checker a host this project may not cite, which is a rule about the project rather than about links. Parked as a `NOTE:` beside that comment in `installer/image/InstallImage.csproj`, saying to add the rule rather than resolve the one URL if such a link appears again. Not a ticket: nothing is wrong today and the fix needs a design call, not a queue entry.

**Tickets filed: none.** Nothing cleared the bar. The one class-level gap worth naming is the tripwire above, which has no instance; everything else was a minor fix made here.

**Accepted tradeoffs confirmed rather than re-litigated.** Three were already recorded with their reasons, and each was checked against the facts instead of taken on trust: the shipped index being outside `docs/` and so unread by both repository checks (verified - it has five links, all into the set, plus the repository address); `docs/README.md` deliberately unlisted (verified - listing it costs 53 errors); and one finding per bad entry per root with several roots, which the tool's README states. All three stand.

**Known gap, owned elsewhere.** `tools/docs-link-check/test_check_links.py` is still not run by CI; `debt-tool-tests-not-run-by-ci` in `plan/` owns wiring every tool's tests in. Run by hand here.

**No migration note, confirmed rather than assumed.** The installed file set is byte-for-byte the same shape (590 files, same top level), and the only product-visible change is the wording of one shipped sentence. `docs/architecture/on-disk.md:11`'s description of `<install>\docs\` is still true as written.

## Expected CI

`Docs` and `Installer` both green: the source-tree check reports 0 errors over `docs/` with the installed set applied, and the check over a locally built Release image reports 0 errors. The `Docs` workflow's new `paths:` entry only widens what triggers it.
