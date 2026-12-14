description: The index that lists the project's documentation was missing ten of the architecture pages; they have been added, and two stale error-count figures in the installer were re-measured.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/README.md, installer/image/installed-docs.txt, installer/image/InstallImage.csproj
difficulty: easy
----

## What landed

Three files changed, 17 insertions and 7 deletions, no code and no tests.

**`docs/README.md`** - ten entries added to the architecture list in the *Project documents* section, in three insertions that preserve `docs/architecture.md`'s own ordering:

- after `sessions-processes-plans.md`: `value-lifetime.md`, `operand-ownership.md`, and `operand-ownership/lending-a-value.md` nested under the latter.
- before `on-disk.md`: `command-line-tools.md`, with `connecting.md` and `command-groups.md` nested under it, and the four group pages (`d4`, `server`, `catalog`, `library`, in `command-groups.md`'s own order) nested a third level under `command-groups.md`.

The summaries are the ticket's proposed lines, used verbatim after reading each page's opening paragraph to check they say what the page says - each one does. The four group pages are linked by the command (`` `dataphor d4` ``) rather than by their page titles ("The D4 group of the dataphor tool"); that is the ticket's proposal, it matches the Group column of `command-groups.md`, and the index already shortens a title elsewhere (`plan-diagram.md` is listed as "The query plan diagram", not its full title).

**`installer/image/installed-docs.txt`** and **`installer/image/InstallImage.csproj`** - the stale figure for how many errors listing `docs/README.md` in the installed set would produce. Both now read **78**, measured 2026-12-14; they read 53 (2026-12-09) and 44 (2026-12-01). The `installed-docs.txt` note previously cited the csproj's older figure by name; since both are now the same number that cross-reference was replaced with a plain series ("it was 53 on 2026-12-09 and 44 on 2026-12-01"), keeping the reasoning that the figure grows with the project's own documents and is not worth quoting without re-running it. One comment line was re-wrapped to keep the block's width even - that is the only cosmetic change in the diff.

## How it was validated

Each command run from the repository root; all four were green.

- Set completeness, the ticket's own one-liner: `comm -13 listed.txt actual.txt` prints nothing, and `comm -23` still prints nothing - every page under `docs/architecture/` is listed, and no listed page is gone.
- `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - **573 files scanned, 4323 links checked, 0 errors**, the predicted rise from 4,313.
- The 78-error measurement, which writes nothing into the tree: `installed-docs.txt` copied to the scratch directory with `README.md` appended, then the same checker run against that copy. 78 errors, and `cut -d: -f1 | sort | uniq -c` confirms all 78 are on `docs/README.md` and none anywhere else. The temporary copy is outside the repository.
- `python tools/docs-size-check/check_size.py` - 65 files checked, 0 over the limit. `python tools/docs-migration-notes/check_notes.py` - 360 entries on 35 pages, 0 errors. Neither changed, as expected: `docs/README.md` is in neither checked set.

No new test and no migration note: a documentation index has no behaviour to characterize and nothing an application, deployment script or extension could notice. No build or `dotnet test` run - the diff touches no source file and the csproj change is inside an XML comment.

## What a reviewer should check

- **The three insertion points.** `git diff docs/README.md` is three contiguous blocks and nothing moves; the claim worth re-reading is that the list's order still matches `docs/architecture.md`'s (that document covers value lifetime and operand ownership right after sessions/processes/plans, at its lines 40-44, and the command-line tools right after hosting/protocol/discovery, at its line 72).
- **The nesting depth.** The four group pages are the first third-level entries (`      - `, six spaces) this index has had. If the suite prefers a flat second level for grandchildren, this is the place to say so.
- **Link case.** Seven of the ten paths are two or three folders deep. The link check compares each path component against the real directory listing, so a wrong letter case would have failed it; no hand verification beyond that was done.
- **Files the diff must not touch**, all confirmed untouched by `git status --short` showing exactly three modified files: `docs/architecture.md` (it links parent pages only and already names all three top-level pages) and `installer/image/docs-README.md` (the shipped index, five links into the installed set, which must grow no architecture entry).
- **Source hygiene.** All three files were edited through Python scripts that read and write bytes, asserting CRLF and the byte-order-mark state before writing; `docs/README.md` and `installed-docs.txt` stay CRLF with no byte-order mark, and the csproj keeps its mark.

## Known gaps

- **The figure goes stale again by design.** 78 was true at the moment of measurement and the next documentation ticket moves it. Both notes say so in their own words; nothing in the tree checks it. That is the state the ticket inherited and it is not a new problem.
- **The follow-on is now unblocked.** `debt-nothing-checks-that-an-index-lists-its-whole-page-set` adds the mechanical check that keeps this list true; it could not land before this ticket because its check failed at HEAD. It passes now - the `comm -13` one-liner that stands in for it prints nothing.
