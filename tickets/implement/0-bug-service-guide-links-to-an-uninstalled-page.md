description: A page in the installed user documentation links to a page the installer does not ship, which turns red in the installer's own checks after the product is built; fix that sentence and add a check that catches the next one straight from the source tree, before anything is built.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: docs/users-guide/dataphor-service.md, tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, installer/image/InstallImage.csproj, .github/workflows/docs.yml, AGENTS.md
difficulty: medium
repro: verified
----
# The service guide links to a page the installer does not ship

Two defects at one site: one dead link in the installed documentation, and the missing guard that let it - and an identical one two days earlier - reach a push.

## What is wrong, and how it was reproduced

`docs/users-guide/dataphor-service.md` links to `../migration-notes/devices-and-connections/column-types-a-device-declares.md`. The link resolves in the repository, so `.github/workflows/docs.yml` is green; the install image ships only the product's own user documentation (the three guides, `docs/images/`, the glossary and the bibliography - the `DataphorImageDocFolder` and `DataphorImageDocFile` lists at the top of `installer/image/InstallImage.csproj`), not `docs/migration-notes/`, so in an installed Dataphor the link leads nowhere. The `Installer` workflow's **Installed documentation links** step reports it after building the image:

```
artifacts/image/release/docs/users-guide/dataphor-service.md:257: error: missing file: ../migration-notes/devices-and-connections/column-types-a-device-declares.md
494 files scanned, 3665 links checked, 1 errors, 0 pending, 17 external
```

Green at 3a25d7b6, red from 6354e169. **The line is 261 at HEAD**, not 257 - the paragraph moved when 6354e169's review commit edited the page above it; it is the `Money` paragraph, whose last sentence is *"[The migration notes](...) have the rest."*

**Reproduced without building anything, 2026-12-09.** A throwaway script walked the pages the image ships (the four folders and two files named in `InstallImage.csproj`), extracted every link with `tools/docs-link-check/check_links.py`'s own `extract_links`, resolved each one and reported the targets outside that set:

```
users-guide/dataphor-service.md:261: NOT SHIPPED: ../migration-notes/devices-and-connections/column-types-a-device-declares.md
493 shipped markdown pages scanned, 1 links leaving the installed set
```

One link, the same one the image build reports, and **no others** - so the whole repair of the documentation is that one sentence. That script was the hypothesis test for the guard below and is not kept; the guard replaces it.

## Why the guard, and where it has to live

`0-bug-security-guide-links-to-an-uninstalled-page` (complete, fixed 2026-12-07 in 3e6f5fb0/a9fbfaa5) was this defect from a link into `docs/architecture/`. Both were written by a stage whose review ran the repository-wide link check, which cannot see the rule, and caught only by a check that needs a four-minute self-contained publish of seven programs in another workflow. A third instance is a matter of time while the rule is unenforceable from the source tree.

So the installed-set rule has to be checkable with nothing but Python, over the repository, in the workflow that documentation changes already run: `.github/workflows/docs.yml`, which triggers on `docs/**` and `tools/docs-link-check/**` and whose runner has `python3` and no .NET toolchain at all.

**The set of installed folders and files must have one definition.** It is in `installer/image/InstallImage.csproj` today, as two MSBuild item lists, and a second hand-written copy inside the checker would drift the first time a guide is added. Move the list into a plain text file that the project file and the checker both read.

### The shared list

`installer/image/installed-docs.txt`, beside the project file that is its only MSBuild reader: it declares what the *installer* ships, so it belongs with the installer rather than under `docs/` or with the checker.

```
# What the MSI's Documentation feature installs, as paths under docs/. Read by
# InstallImage.csproj (which copies them) and by tools/docs-link-check/check_links.py
# --installed-set (which refuses a link from one of these pages to anything else).
# A folder entry ends with "/" and takes the whole folder; anything else is one file.
users-guide/
developers-guide/
reference/
images/
glossary.md
bibliography.md
```

Both halves were measured on 2026-12-09 before this ticket was written, so neither is speculative:

- **MSBuild reads it.** `ReadLinesFromFile` into an item, a `Condition` dropping blank and `#` lines, an `EndsWith('/')` condition splitting folders from files, and `@(items->'%(Identity)'->TrimEnd('/'))` for the folder names - all confirmed working in a scratch project, producing exactly `users-guide | developers-guide | reference | images` and `glossary.md | bibliography.md`. The list has to be read in a target (`ReadLinesFromFile` is a task), so add a small target and put it in `_DataphorComputeImage`'s `DependsOnTargets`; the two `ItemGroup`s at the top of the project file go away and nothing else about the image changes.
- **It can be verified in seconds, without building the image.** `dotnet msbuild installer/image/InstallImage.csproj -t:<the new target> -getItem:DataphorImageDocFolder` prints the items the target produced; `-getItem` after `-t:` was confirmed to work. Use this rather than a four-minute image build while iterating.

One behaviour to keep rather than inherit by accident: the existing `DataphorImageDocFile` destination is `docs\%(Filename)%(Extension)`, which flattens. Both file entries are at the docs root today, so nothing is flattened in fact - but compute the destination from the entry's own relative path, so that a later entry such as `reference/thing.md` lands where the list says.

### The check

A `--installed-set FILE` option on `tools/docs-link-check/check_links.py`, read the way `--pending` already reads its file (entries resolved against each root given, so `check_links.py docs --installed-set installer/image/installed-docs.txt` means what it looks like):

- For a scanned `.md` file **inside** the installed set, an internal link whose resolved target is **not** inside the installed set is an error, naming the destination and the list file. A file outside the set is scanned exactly as it is today.
- The existing findings win where they both apply: a target that is missing or wrong-case is already reported, and one finding per link is enough.
- This catches the two shapes that get through today: a link into a `docs/` folder the image leaves out (`docs/architecture/`, `docs/migration-notes/`, `docs/contributing/`, `docs/modernization-plan.md`) and a link out of `docs/` altogether (`../../AGENTS.md`, which resolves in the repository because the checker's boundary is the repository root).
- **An entry that does not exist on disk is an error too**, so that renaming a shipped folder cannot quietly empty the set and silence the check.
- Then one step change in `docs.yml`: pass the option on the existing *Documentation links* step, and add `installer/image/installed-docs.txt` to both `paths:` filters, because a change to the list must re-run the check that reads it (the inclusion-filter note already in that file applies).

The `Installer` workflow needs no change: after the image is built, a link leaving the set simply is a missing file there, which is what it already reports.

### Prove the guard before fixing the link

Run the new check at HEAD with the link still in place and keep the output for the handoff: it must report `docs/users-guide/dataphor-service.md:261`. A guard added and demonstrated only against a fixture it was written with has not been shown to catch the thing it exists for.

## The sentence

Repoint or restate - do not add `docs/migration-notes/` to the image, and do not write an absolute `https://github.com/...` URL (the project file's own comment says why at length: `master` is still the 3.x tree, and a shipped page must not cite a branch that moves). No shipped page covers the `Money` column alteration, and the paragraph already carries the statement a reader needs (`alter table ... type numeric(28,8)`), so the pattern here is the one many shipped pages already use for a repository document: name it in prose with its path in a code span and no link. `docs/users-guide/installing-dataphor.md:94` and `docs/reference/call-level-interface.md:7` are the models; the previous instance of this bug instead repointed to a page that does ship, which is the better answer when one exists.

Suggested wording for the tail of the paragraph at `docs/users-guide/dataphor-service.md:261`, free to improve:

> *The column types a device declares* (`docs/migration-notes/devices-and-connections/column-types-a-device-declares.md` in the source repository) has the rest.

## The rule in AGENTS.md

One sentence added to the *Links under `docs/` must resolve* bullet (line 205, under *Rules that are easy to break*): a page the installer ships may link only to pages it also ships, naming `installer/image/installed-docs.txt` as what says which those are and the command that checks it. Keep it to a sentence - the bullet is already long, and `tools/docs-link-check/README.md` is where the option gets its paragraph.

## Not in scope, and two things to park

- **No migration note.** Nothing an application, a deployment script or a C# extension can notice changes: the installed file set is identical, and one shipped sentence is reworded.
- **No new CI step for `test_check_links.py`.** Those tests are still run by hand; `debt-tool-tests-not-run-by-ci` (in `plan/`) owns wiring every tool's tests in, discovery-style, and must not be pre-empted. Run them by hand and say so in the handoff.
- **Tripwire, park as a `NOTE:` at the list file.** The shipped index is `installer/image/docs-README.md`, installed as `docs/README.md`. It is outside `docs/`, so neither the repository-wide check nor this new guard ever reads its links; only the post-build image check does. Fine while it is one short page of six links, all of them into the set.
- **Tripwire, park as a `NOTE:` at the list file.** `docs/README.md` in the repository is *not* in the installed set and must not be listed: it indexes every document under `docs/`, 44 of its links pointing at repository documents the image leaves out, so listing it would make it a shipped page and produce 44 errors. The consequence is that a link from a shipped page to `../README.md` would be reported although the image does have a file at that path - it is a different document, with different anchors. No shipped page has such a link today (measured 2026-12-09, over all 493 shipped pages).

## TODO

- Add `installer/image/installed-docs.txt` with the four folders and two files, the comment header, and the two `NOTE:` lines above.
- Teach `InstallImage.csproj` to read it: a target with `ReadLinesFromFile`, the blank/`#` and folder/file split, `DataphorImageDocFolder` and `DataphorImageDocFile` built from the entries, that target in `_DataphorComputeImage`'s `DependsOnTargets`, and the two static `ItemGroup`s removed. Compute a file entry's destination from its own relative path. Keep the surrounding comment true - it names the folders in prose.
- Verify that read with `dotnet msbuild installer/image/InstallImage.csproj -t:<new target> -getItem:DataphorImageDocFolder -getItem:DataphorImageDocFile` (seconds, builds nothing).
- Add `--installed-set FILE` to `tools/docs-link-check/check_links.py`: parse the list, error on an entry that is not on disk, and error on a link from a file inside the set to a target outside it.
- Run the new check **before** touching the page and record that it reports `docs/users-guide/dataphor-service.md:261`.
- Fix the sentence at `docs/users-guide/dataphor-service.md:261`. Preserve the file's line endings and byte-order-mark state.
- Add cases to `tools/docs-link-check/test_check_links.py`: a fixture tree with a shipped page linking out (error) and a non-shipped page linking to the same place (no error), and a list entry that does not exist (error). One case per behaviour.
- Update `tools/docs-link-check/README.md` - the option, its file format, and that the list is the installer's own declaration rather than a copy.
- Add the sentence to the *Links under `docs/` must resolve* bullet in `AGENTS.md`.
- Pass `--installed-set installer/image/installed-docs.txt` on the *Documentation links* step of `.github/workflows/docs.yml`, and add that path to both `paths:` filters.
- Run and report: `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` (0 errors), `python -m unittest discover -s tools/docs-link-check`, `python tools/docs-size-check/check_size.py`. The image build (`dotnet build installer/image/InstallImage.csproj -c Release`, then the checker over its `docs\`) is the end-to-end proof: run it if it fits the time budget, and say in the handoff whether you did - CI's `Installer` job runs it either way.
- Confirm in the handoff that the next `Installer` and `Docs` runs are expected green, and name what you ran.
