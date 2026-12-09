description: A page in the installed user documentation linked to a page the installer does not ship; that sentence is fixed, and a new check now catches the next one straight from the source tree, before anything is built.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: docs/users-guide/dataphor-service.md, installer/image/installed-docs.txt, installer/image/InstallImage.csproj, tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, .github/workflows/docs.yml, AGENTS.md
difficulty: medium
----
<!-- resume-note -->
RESUME: A prior agent run on this ticket did not complete.
  Prior run: 2026-12-09T09:01:12.789Z (agent: claude)
  Log file: c:\Projects\DataphorModernized\modernization\tickets\.logs\0-bug-service-guide-links-to-an-uninstalled-page.review.2026-12-09T09-01-12-788Z.log
Read the log to see what was done. Resume where it left off.
If the prior run hit a timeout or repeated error, be cautious not to rush into the same situation.
<!-- /resume-note -->
# The service guide links to a page the installer does not ship

Both halves of the ticket landed: the one dead link in the installed documentation is gone, and the rule it broke is now checkable from the source tree.

## What changed

**One definition of what the installer ships.** `installer/image/installed-docs.txt` is new: four folder entries (`users-guide/`, `developers-guide/`, `reference/`, `images/`) and two file entries (`glossary.md`, `bibliography.md`), as paths under `docs/`, with a comment header giving the format. Two readers, no copy:

- `installer/image/InstallImage.csproj` reads it in a new target, `_DataphorReadInstalledDocsList`, which `_DataphorComputeImage` now depends on. The two static `ItemGroup`s that held the lists are gone. A file entry now carries its own path under `docs/` as `DataphorImageDocPath` metadata, so an entry in a subfolder would be installed where the list says - the old destination was `docs\%(Filename)%(Extension)`, which flattened. Both entries are at the `docs/` root today, so no installed path changes.
- `tools/docs-link-check/check_links.py` reads it through a new `--installed-set FILE` option: a link from a page inside that set to a target outside it is an error, a page outside the set is checked exactly as before, and a listed path that does not exist on disk is an error too (reported against the list file and its line number).

**The guard is wired into the workflow a documentation change already runs.** `.github/workflows/docs.yml`'s *Documentation links* step now passes `--installed-set installer/image/installed-docs.txt`, and `installer/image/installed-docs.txt` is in both `paths:` filters so that editing the list re-runs the check that reads it. The `Installer` workflow is untouched: over a built image, a link leaving the set already is a plain missing file.

**The sentence.** `docs/users-guide/dataphor-service.md:261` (the `Money` paragraph) now names the migration-notes page in prose with its path in a code span and no link, the pattern `docs/users-guide/installing-dataphor.md:94` and `docs/reference/call-level-interface.md:7` already use. Nothing was added to the install image and no `https://github.com/...` URL was written.

**The rule is written down** in the *Links under `docs/` must resolve* bullet of `AGENTS.md` (one sentence) and in `tools/docs-link-check/README.md` (the option, its file format, and that the list is the installer's own declaration rather than a copy).

## The guard was demonstrated against the real defect before the fix

Run at HEAD (4b73a545) with the dead link still in the page, which is the point of the exercise - a guard shown only against its own fixture has not been shown to catch the thing it exists for:

```
docs/users-guide/dataphor-service.md:261: error: not installed: docs/migration-notes/devices-and-connections/column-types-a-device-declares.md is outside the set installer/image/installed-docs.txt declares: ../migration-notes/devices-and-connections/column-types-a-device-declares.md
557 files scanned, 4199 links checked, 1 errors, 0 pending, 18 external
```

One link, at the line the ticket named, and no others. After the sentence was fixed: `557 files scanned, 4198 links checked, 0 errors` (one fewer link, because the link became prose).

## What to run

```
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt   # 0 errors
python -m unittest discover -s tools/docs-link-check                                                  # 19 tests, OK
python tools/docs-size-check/check_size.py                                                            # 49 files, 0 over
python tools/docs-migration-notes/check_notes.py                                                      # 291 entries, 0 errors
dotnet msbuild installer/image/InstallImage.csproj -t:_DataphorReadInstalledDocsList -getItem:DataphorImageDocFolder -getItem:DataphorImageDocFile
dotnet build installer/image/InstallImage.csproj -c Release                                           # end-to-end, ~1.5 min incremental here
python tools/docs-link-check/check_links.py artifacts/image/release/docs                              # over the built image
```

All of those were run and all pass. The `-getItem` run prints exactly `users-guide | developers-guide | reference | images` and the two absolute `docs\*.md` paths, which is what the two deleted `ItemGroup`s produced. The image build was 0 errors (220 pre-existing warnings) and the link check over its `docs\` reports `494 files scanned, 3664 links checked, 0 errors, 0 pending, 17 external` - one link fewer than the 3665 the red `Installer` run reported, and no errors.

Worth checking by hand, since no test covers it: that the image's `docs\` folder still holds the same set of files it did before (`find artifacts/image/release/docs -type f` gives 590), and that the folder has no leftovers - the build's mirror step deletes what it did not put there, so a mistake in the list would have shown up as a missing or deleted page rather than as a build error.

## Tests added

In `tools/docs-link-check/test_check_links.py`, one new class (`InstalledSetTest`) over a fixture tree where `users-guide/` and `glossary.md` are shipped and `architecture/` is not:

| Test | What it pins |
| --- | --- |
| `test_a_shipped_page_may_link_inside_the_set_and_not_outside_it` | the boundary itself: the shipped page's link to `../glossary.md` is clean and its link to `../architecture/notes.md` is an error naming the resolved target |
| `test_a_page_the_installer_leaves_out_may_link_to_the_same_place` | the option narrows nothing else: a page outside the set linking to that same `architecture/notes.md` is clean |
| `test_a_listed_path_that_does_not_exist_is_an_error` | a renamed shipped folder fails the check instead of emptying the set and making it pass by checking nothing |

Nothing was added for the MSBuild side: reading a list into two item lists is wiring, there is no MSBuild test harness in this repository, and it is covered by the `-getItem` run and the image build above.

## Known gaps and judgement calls, for the review to weigh

- **Two tripwires are parked as `NOTE:` lines in `installed-docs.txt`'s header**, as the ticket asked, not as tickets. First: the shipped index is `installer/image/docs-README.md` (installed as `docs/README.md`), which sits outside `docs/`, so neither repository check ever reads its links - only the check over a built image does. Fine while it is one short page of six links, all into the set. Second: the repository's own `docs/README.md` is deliberately not listed and must not be, because listing it would make it a shipped page and produce 44 errors; the consequence is that a link from a shipped page to `../README.md` would be reported although the image does have a file at that path - a different document, with different anchors. No shipped page has such a link today.
- **Whole-line comments only.** Both readers strip a line whose first non-blank character is `#`; a trailing comment on an entry (`users-guide/ # the main guide`) is not supported and would become a bogus entry. It would not pass silently - the checker reports it as a listed path that does not exist - but the file's header is the only place the format is stated.
- **With several roots, a missing entry is reported once per root.** The entries are resolved against each root, the way `--pending` targets are, so two roots give two findings for one bad entry. Harmless for the two ways this is actually run (one root each), and the alternative - accepting an entry that exists under any root - would weaken the check.
- **An emptied list file is caught on both sides**, deliberately, because neither side alone would notice: the checker refuses a list that names nothing (exit 2), and the MSBuild target fails the build if the list produces no folder and no file. Without that, an emptied list would ship an image with no documentation and a link check that passes because there is nothing to check.
- **No migration note**, and that was checked rather than assumed: the installed file set is identical (same 590 files in the image), and the only product-visible change is the wording of one shipped sentence. `docs/architecture/on-disk.md:11`'s description of `<install>\docs\` is still true as written.
- **`tools/docs-link-check/test_check_links.py` is still not run by CI.** `debt-tool-tests-not-run-by-ci` (in `plan/`) owns wiring every tool's tests in, discovery-style, and was deliberately not pre-empted; the tests above were run by hand.

## Expected CI

`Docs` and `Installer` are both expected green on the next run: the source-tree check reports 0 errors over `docs/` with the installed set applied, and the image check reports 0 errors over a locally built Release image. The `Docs` workflow's new `paths:` entry only widens what triggers it.
