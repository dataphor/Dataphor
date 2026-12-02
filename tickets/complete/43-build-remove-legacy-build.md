description: The old solution file at the top of the repository, which had not been able to build for weeks, is deleted, and every place that described it as present now says it is gone.
architecture: docs/modernization-plan.md#ws1-build-and-workspace
files: Dataphor.sln (deleted), AGENTS.md, README.md, docs/contributing/README.md, docs/modernization-plan.md, docs/migration-notes/building-from-source.md, tools/docs-migration-notes/pages.tsv
----
## What landed

`Dataphor.sln` - 591 lines naming 43 projects, the solution the product was built from before the port - is deleted. `Dataphor.slnx` is the only solution the build uses, and the one `.sln` left anywhere in the tree is inside the parked `legacy/` folder, which nothing builds.

Nothing read the deleted file: no script under `tools/` and no workflow under `.github/` globs `*.sln` or names it, so the build is the proof that removing it changed nothing. Five prose records that stated it was present were rewritten to say it is gone - `AGENTS.md`, the root `README.md`, `docs/contributing/README.md`, and two rows of `docs/modernization-plan.md` (the old-to-new path table, whose row stays so that a pre-move path can still be looked up, and the WS1 work-item row). `docs/migration-notes/building-from-source.md` carries the entry an application would read, with `Dataphor.sln` in its *Look for* cell.

`legacy/` was deliberately left alone, and the work-item row now says so and why: the only remaining matches for the work item's original wording - one solution and twelve `packages.config` files - are all inside it, and parked code is excluded from the build and not to be tidied. A reader who greps the tree and finds those files has found parked code, not unfinished work.

One deviation from the implement ticket, recorded here because the next reader of that page will want to know: the migration-notes page already carried a `planned` entry for exactly this change, so that entry was flipped to `done` and rewritten rather than a second entry being added beside it, per the index's own rule that an entry is marked `planned` while decided and `done` once the code has changed. The reorganization entry on the same page, which said the legacy solution "is at the root", was amended to say it has since been deleted. Both edits changed their entries' text, so both keys in `tools/docs-migration-notes/pages.tsv` were updated, which is the documented response to a `changed` finding.

## Review findings

Read the implement diff (`ticket(implement): build-remove-legacy-build`) before the handoff summary, then re-derived every factual claim in it from the tree rather than taking it on trust.

**Checked and correct.** The deletion itself - no `*.sln` glob in `tools/` or `.github/workflows/`, nothing naming the file, and the only surviving `.sln` is `legacy/libraries/Documentation/Source/DocSamples.sln`. The migration-note flip is the right reading of the page convention, and would otherwise have left two entries for one change; its claim that the batch files are gone too holds (no `.bat` or `.cmd` file exists anywhere outside `.git`). Both `pages.tsv` key updates are correct and `check_notes.py` accepts the page. Line endings and byte-order marks: all six edited files were CRLF with no byte-order mark before and after, and the working-tree diff is confined to the lines intended.

**Found and fixed in this pass.** Three wrong or redundant sentences, all in prose this change was responsible for:

- `README.md` - the half-bullet the implementer deliberately left standing, "builds the engine, the client protocol libraries and four system libraries. Everything else is still being converted", is false, and it is false in a way that matters here: it is precisely the claim that would mean the old solution could *not* be deleted yet. `Dataphor.slnx` names 48 projects covering the engine, the hosts, the client and Windows user-interface assemblies, eleven libraries, a sample and the test projects, and no project file outside `legacy/` is in the old format at all. Rewritten to say that, and to put the deletion where it follows from it. The implementer was right to flag this rather than guess, and right that it was not a silent fix.
- `README.md` - the bullet above it, "The Windows client and Dataphoria compile on .NET 10 but have not yet been run there; that is the largest remaining piece of work", is also false. `ui-windows-client-runs` landed on 2026-11-29 (the samples driven end to end, all 70 shipped node types exercised) and the Dataphoria display and designer work landed after it. Rewritten, pointing at the node type checklist, which is the record of what was actually exercised.
- `AGENTS.md` - "`Dataphor.slnx` is the build, and the only solution the build uses" stated the same thing twice; tightened to one clause.

**Found and filed, not fixed here.** The first bullet of the same README section still quotes "62 of 76 existing D4 regression scripts pass untouched", a figure measured during the baseline survey a year ago, while the harness now runs a far larger set. Stating the current number needs a full suite run, which is out of reach inside a ticket, and the instance is not the real problem: three of the three bullets in that section were wrong because nothing owns the section and the release checklist has no step that re-reads it. Filed as `backlog/debt-readme-status-section-goes-stale`, with the point fix and the checklist step as two arms and the "reduce it to a pointer at the plan" alternative weighed rather than assumed. Checked the board for a ticket already claiming `README.md` before filing: the three that mention it are about generated reference pages and the .NET spike, none about this section.

**Tripwires: none.** Nothing found here is conditional - the stale sentences were wrong today, not wrong if something happens later - so there was nothing to park as a `NOTE:` at a site.

**Accepted tradeoffs: none at these sites.** No `NOTE:` of that kind sits in any file this change touches.

## Validation

- `dotnet build Dataphor.slnx` - 0 errors, 204 warnings (the pre-existing warning set), 38 s.
- `python tools/docs-migration-notes/check_notes.py` - 247 entries on 18 pages, 0 errors.
- `python tools/docs-size-check/check_size.py` - 42 files, 0 over the limit.
- `python tools/docs-link-check/check_links.py docs` - 4,006 links, 0 errors. The checker only walks folders, so the one link added to the root `README.md` was confirmed by hand against the file it names.
- Re-grep for whole-word `Dataphor.sln` outside `.git`, `legacy/`, `artifacts/` and `tickets/`: seven hits in five files, every one describing the file as deleted.

**No tests, by the project's own rule rather than by omission.** The diff touches no source file, so there is no targeted set to name and no neighbouring fixture a regression could show up in; the green build is what proves no project read the deleted solution. A test asserting the file's absence would pin the deletion rather than any behaviour of the system.
