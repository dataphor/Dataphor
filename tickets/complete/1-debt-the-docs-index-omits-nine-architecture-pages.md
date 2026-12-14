description: The index that lists the project's documentation was missing ten of the architecture pages; they have been added, two stale error-count figures in the installer were re-measured, and a wrong count of the old command-line programs was corrected everywhere it had been copied.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/README.md, docs/architecture.md, docs/migrating-to-4.0.md, docs/migration-notes.md, docs/migration-notes/command-line-tools.md, installer/image/installed-docs.txt, installer/image/InstallImage.csproj
----

## What landed

Documentation only, no code and no tests, across two commits.

`ticket(implement): debt-the-docs-index-omits-nine-architecture-pages` added ten entries to the architecture list in the *Project documents* section of `docs/README.md`, in three insertions that preserve the ordering `docs/architecture.md` uses: `value-lifetime.md`, `operand-ownership.md` and `operand-ownership/lending-a-value.md` after `sessions-processes-plans.md`, and `command-line-tools.md` with its two children and the four command-group pages before `on-disk.md`. It also re-measured the figure both installer files quote for how many errors listing `docs/README.md` in the installed documentation set would produce - 78, replacing 53 in `installer/image/installed-docs.txt` and 44 in `installer/image/InstallImage.csproj`.

The review pass corrected a factual error the index entry had inherited, and touched six files in total; the details are below.

## Review findings

**Read first, then the handoff.** The implement diff was read before the handoff summary, as three contiguous insertions plus the two figure edits.

**Checked and correct.**

- *Set completeness.* Every one of the 28 pages under `docs/architecture/` is now listed in `docs/README.md`, and no listed page is gone: `comm -13` and `comm -23` over the listed set and the real directory listing both print nothing.
- *Ordering.* The list's order matches `docs/architecture.md`'s own order of links, page for page, including the two new positions.
- *Nesting.* The four group pages are this index's first third-level entries. Their indentation is correct Markdown (parent content column 6, child indent 6), so they render as a third level rather than as a code block. Depth itself is a judgement call, flagged by the implementer for a human; it is left as it is, because the alternative - flattening grandchildren to the second level - would put the four `dataphor` groups at the same level as `command-groups.md`, which is the page that enumerates them.
- *Summaries against pages.* All ten were re-read against the opening paragraph of the page each one names, and nine say what their page says. The tenth is the finding below.
- *The 78-error figure.* Reproduced independently: `installed-docs.txt` copied outside the repository with `README.md` appended, then `tools/docs-link-check/check_links.py` run against that copy - 78 errors, and all 78 are on `docs/README.md`, none anywhere else. Still 78 after this pass's own edits, which add and remove no links.
- *The untouched half of the same comment.* The sentence the implementer left alone claims that no shipped page links to anything resolving to `docs/README.md`, over 493 shipped pages, measured five days earlier. Both halves were re-measured: still exactly 493 shipped Markdown pages, and resolving every relative link in all of them yields no link to `docs/README.md`. The date in that sentence was moved to today's, since it was re-measured rather than assumed.
- *Reachability of the pages the index does not name.* `docs/README.md` names 158 of the 572 Markdown files under `docs/`, the rest being reached through the sub-indexes of the reference and guide trees, which is the intended shape. The three pages outside the reference tree that the root index does not name - `contributing/build-and-test.md`, `developers-guide/d4-programming-topics.md`, `developers-guide/realsql.md` - are each linked from their own folder's index, so none is an orphan. Nothing filed: the general check belongs to `debt-nothing-checks-that-an-index-lists-its-whole-page-set`.
- *Files the diff must not touch.* `installer/image/docs-README.md`, the shipped index, is untouched and grew no architecture entry.
- *Source hygiene.* All six files edited in this pass are CRLF with no byte-order mark before and after, asserted by the script that wrote them. The handoff's claim that `InstallImage.csproj` "keeps its mark" is inaccurate as worded - that file has no byte-order mark, before or after - but its state is in fact preserved, so there was nothing to correct in the tree.

**Found and fixed in this pass.**

- *A wrong count of the old command-line programs, in six places.* The new index entry read "the five 3.1 executables, kept with their names and switches, and `dataphor`", which adds up to six programs. `docs/architecture/command-line-tools.md` is explicit that the runtime layout holds five deployment and administration programs of which **four** are 3.1's - `D4Runner.exe`, `DAEServer.exe`, `DAEService.exe`, `DAEConfigUtil.exe` - and the fifth is `dataphor`; the user's guide and the migration note name the same four. The wrong figure was not invented by this ticket: it was copied from `docs/architecture.md`, and the same phrase had spread to the migration note, its index entry, the migration guide's step list and the index's own migration-notes line. All six now read "four", a local and obvious documentation fix made where it was met. The same entry also dropped the word "tool" from "the one tool new commands are added to", which was restored.
- *A ragged comment block.* The re-measurement left an 80-column line in a block that wraps near 100 in `installed-docs.txt`; the four lines were re-flowed. Cosmetic.

**Tripwires recorded: none, and the reason.** The one conditional concern this change carries - that the 78 and the 493 go stale the next time a document is added - is already stated in both comments in their own words, and the mechanical check for the index half is already a filed ticket. A `NOTE:` would restate the comment above it.

**Tickets filed: none, and the reason.** The one defect found resolves in five one-word edits with no design or compatibility surface behind it, which the project's "bugs met along the way" rule fixes in the ticket that meets it rather than queues. Nothing else rose past a wording nit.

**Declined findings: none.** No accepted-tradeoff `NOTE:` sits at any site this change touches.

## How it was validated

Every documentation gate in `.github/workflows/docs.yml` and `hygiene.yml`, run from the repository root after the review pass's edits, all green:

- `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 573 files, 4323 links, 0 errors.
- `python tools/docs-size-check/check_size.py` - 65 files, 0 over the limit.
- `python tools/docs-migration-notes/check_notes.py` - 360 entries on 35 pages, 0 errors.
- `python tools/docs-d4-check/check_d4.py --classes tests/goldens/registered-classes.txt docs` - 1094 class names, 0 errors; `check_quotes.py` - 6 quoted statements, 0 errors.
- `python tools/path-hygiene-check/check_paths.py` - 4125 files, 0 findings.
- `dotnet msbuild installer/image/InstallImage.csproj -t:Restore` - the edited project file still loads; its XML parses.

**No test run and no build of the solution, deliberately.** The diff touches no source file; `InstallImage.csproj` is not in `Dataphor.slnx` and its only change is inside an XML comment, so MSBuild loading that project is the whole of what a build would have proved. **No new test**: a documentation index has no behaviour to characterize, and the mechanical check that would hold it true is the filed follow-on ticket's subject. **No migration note**: nothing here is something an application, a deployment script or a custom extension could notice - the one entry that changed is a migration note whose own wording was corrected, not a new change to record.

## Follow-on

`debt-nothing-checks-that-an-index-lists-its-whole-page-set` is unblocked: the check it adds failed at the head of the branch before this ticket and passes now.
