description: The old solution file at the top of the repository, which had not been able to build for weeks, is deleted, and the five places that described it as present now say it is gone.
architecture: docs/modernization-plan.md#ws1-build-and-workspace
files: Dataphor.sln (deleted), AGENTS.md, README.md, docs/contributing/README.md, docs/modernization-plan.md, docs/migration-notes/building-from-source.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
----
## What landed

`Dataphor.sln` - 591 lines naming 43 projects, the solution the product was built from before the port - is deleted (`git rm`). `Dataphor.slnx` is the only solution the build uses.

Nothing in the repository built through it: the re-grep before deleting (whole-word `Dataphor.sln`, so the 48-project `Dataphor.slnx` did not mask it, excluding `legacy/`, `artifacts/`, `tickets/` and `.git`) found only prose. No script in `tools/` or `.github/workflows/` globs `*.sln`; the grep for `sln` in both trees, with `.slnx` filtered out, returned nothing at all.

## The ticket said three prose records; there were five

This is the main thing for a reviewer to check. The ticket named `AGENTS.md`, `docs/modernization-plan.md:180` and `docs/modernization-plan.md:245`. The grep also found two the ticket did not know about, both of which stated as fact that the file was present, so both had to change:

- **`README.md:91`** said "until it is, the old solution (`Dataphor.sln` at the repository root) needs Visual Studio and .NET Framework 4.5.2 targeting packs". Replaced with a sentence saying that solution is deleted and nothing here needs Visual Studio or the targeting packs any more. The bullet's preceding status claims ("builds the engine, the client protocol libraries and four system libraries", "Everything else is still being converted") are **left exactly as they were**: they are about project conversion, not about the solution file, and re-auditing them is outside this ticket. A reviewer may judge "Everything else is still being converted" to be stale now that no project file outside `legacy/` is in legacy format - that is a separate finding, not something this ticket silently fixed.
- **`docs/contributing/README.md:18`**, the *Which solution* section, described the older `.sln` as sitting beside the `.slnx` and said it would be deleted "when the legacy build goes". Rewritten to say it is deleted.

The three records the ticket did name:

- **`AGENTS.md:139`**, *Build and test*: the explanation of the unbuildable root solution and the forward reference to this work item are gone; what survives is the instruction to name the `.slnx`.
- **`docs/modernization-plan.md:180`**, the old-to-new path table row: the row stays (its job is to let someone reading a pre-move ticket find where a path went); its destination now reads "moved to `Dataphor.sln` at the root, then deleted by `build-remove-legacy-build`; the build is `Dataphor.slnx` at the root".
- **`docs/modernization-plan.md:245`**, the WS1 work-item row: records what landed and states explicitly that `legacy/` was left alone, naming the one solution and the twelve `packages.config` files inside it and why parked code is not tidied. That paragraph exists so that a future reader who greps and finds twelve `packages.config` files does not re-open the question.

## Deviation from the ticket: the migration note is an existing entry flipped, not a new one

The ticket asked for a **new** entry on `docs/migration-notes/building-from-source.md`. The page already carried a `planned` entry for exactly this change - "The repository builds with `dotnet build`; the old solutions and batch files are gone." - and the index's own maintenance rule is "Mark an entry **planned** while it is only decided and **done** once the code has changed". So that entry was flipped to `done` and rewritten rather than a second entry being added beside it; adding one would have made two entries for one change.

The rewritten entry carries what the ticket asked for: `Look for: Dataphor.sln`, and a `What to do` cell saying to build `Dataphor.slnx` and that a script, project reference, CI job or editor configuration naming the old solution must be repointed. Its claim about batch files was checked and holds - there is no `.bat` or `.cmd` file anywhere in the tree outside `.git`, `legacy/` included.

The **reorganization entry** was also amended, as the ticket asked me to decide: it said "the legacy solution is at the root as `Dataphor.sln`", which this change makes false, so it now says the solution moved from `Dataphor/` to the root "where it has since been deleted". Its `Look for` cell is unchanged and still names `Dataphor.sln`, which is correct - an application or extension that references the old path is still the reader of that entry.

Both edits changed their entries' `Change` text, so both keys in `tools/docs-migration-notes/pages.tsv` were updated (`a029e47621ce` → `5325e85b25ba`, `bd1b20f3230e` → `0fd588464b9d`), which is the documented fix for a `changed`/`unkeyed` finding: update the key, do not re-decide the page.

## What was deliberately not done

Everything matching the work item's "remaining legacy solutions and `packages.config` files" that is **inside `legacy/`**: `legacy/libraries/Documentation/Source/DocSamples.sln` and twelve `packages.config` files under `legacy/Dataphoria/` and `legacy/libraries/`. `legacy/` is parked code, excluded from the build and not to be fixed. Those are the only `.sln` and `packages.config` files left in the tree, so after this change nothing outside `legacy/` describes a build that does not exist.

## Validation run

- `dotnet build Dataphor.slnx` - 0 errors, 204 warnings (the pre-existing WFDEV/CS warning set), 40 s.
- `python tools/docs-migration-notes/check_notes.py` - 247 entries on 18 pages, **0 errors**.
- `python tools/docs-size-check/check_size.py` - 42 files, 0 over the limit.
- `python tools/docs-link-check/check_links.py docs` (the link checker `.github/workflows/docs.yml` runs) - 4,006 links, 0 errors.
- Re-grep for whole-word `Dataphor.sln` after the edits: six hits in five files, every one of them describing the file as deleted.

**No tests, and no test filters.** Deleting a file no build reads changes no behaviour; the build is the proof. A test asserting the file is absent would pin the deletion rather than any behaviour. Per the project's stage rule, no targeted test set applies because the diff touches no source file.

## What a reviewer should check

- The two extra prose records (`README.md`, `docs/contributing/README.md`) read correctly in context - particularly whether leaving `README.md`'s "Everything else is still being converted" untouched is the right call or should be its own finding.
- Whether flipping the `planned` entry was the right reading of the page's convention, versus the new entry the ticket asked for.
- Line endings, indentation and byte-order-mark state: every edited file was CRLF with no BOM before and after; edits were applied with Python reading and writing `newline=''` so no normalisation could occur. `git diff --stat` should show only the intended lines.
