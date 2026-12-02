description: Delete the old solution file still sitting at the top of the repository, which has not been able to build for weeks and only misleads anyone who opens it first.
architecture: docs/modernization-plan.md#ws1-build-and-workspace
files: Dataphor.sln, AGENTS.md, docs/modernization-plan.md, docs/migration-notes/building-from-source.md
difficulty: easy
----
## What this is

`Dataphor.sln`, 591 lines naming 43 projects, is the solution the product was built from before the port. It no longer builds and cannot: its .NET Framework projects reference projects that are now `net10.0`, and the project files it names have either been converted or deleted. `AGENTS.md` already tells a reader to name the `.slnx` instead and points at this work item as the one that removes the old file. `Dataphor.slnx`, with 48 projects, is the build.

The gate on this item was every live project being converted. That is now true: no project file outside `legacy/` is in legacy format, re-measured 2026-12-01 after `installer-msi` deleted `Setup/`, which held the last one.

## Scope: one file, and the records that describe it

Delete `Dataphor.sln`. Then correct the three places that describe it as present:

- **`AGENTS.md`**, in *Build and test*, says the legacy `Dataphor.sln` is still at the root, that it no longer builds, and that this item deletes it. Reduce that to the instruction that survives — name the `.slnx` — and drop the explanation of a file that is gone.
- **`docs/modernization-plan.md:180`**, a row in the [Repository layout](../../docs/modernization-plan.md#repository-layout) old-to-new path table, maps `Dataphor/Dataphor.sln` to "`Dataphor.sln` at the root, until `build-remove-legacy-build` deletes it". The table's job is to let someone reading a pre-move ticket or commit find where a path went, so the row stays; change its destination to say the legacy solution is deleted and the build is `Dataphor.slnx`.
- **`docs/modernization-plan.md:245`**, the WS1 work-item row for this item. Record what landed, and say explicitly that `legacy/` was left alone and why.

## What is deliberately not in scope

The item as written in the plan says "the remaining legacy solutions and `packages.config` files". Two sets match that description and both are inside `legacy/`, which `AGENTS.md` describes as parked code, excluded from the build and not to be fixed:

- `legacy/libraries/Documentation/Source/DocSamples.sln`
- twelve `packages.config` files under `legacy/Dataphoria/` and `legacy/libraries/`

Leave every one of them. They are not part of any build, nothing resolves them, and touching parked code to tidy it is the opposite of what parking it was for. Those are the only `.sln` and `packages.config` files in the tree besides the root solution, so after this change nothing outside `legacy/` describes a build that does not exist. Say that in the handoff and in the plan row, so the next reader does not re-open the question.

## A migration note is owed

An extension author or a build script can contain the literal string `Dataphor.sln` — the existing entry in `docs/migration-notes/building-from-source.md` already names it in a `Look for` cell, as part of the reorganization entry, where it describes the legacy solution as being at the root. That statement becomes false here, so this change is one an application or deployment script can notice and it needs its own entry on that page in the same commit:

- what changed: the legacy solution file is deleted; the build is `Dataphor.slnx`
- `Look for`: `Dataphor.sln`
- what to do: build `Dataphor.slnx`; a script or project that named the old solution must be repointed

Check whether the existing reorganization entry should also be amended so it no longer says the legacy solution is at the root — read the page's own convention for amending a landed entry before deciding, and follow `tools/docs-migration-notes/README.md`. The page is capped at 4,000 words, so run `python tools/docs-size-check/check_size.py` afterwards as well as `python tools/docs-migration-notes/check_notes.py`.

## Edge cases & interactions

- **Something still building through the old solution.** Nothing in the repository does — not `.github/workflows/`, not `Directory.Build.props`/`.targets`, not the Python tools, not the installer projects; the only mentions are the three prose records above. Re-grep for `Dataphor.sln` before deleting, matching it as a whole word so that the 48-project `Dataphor.slnx` does not hide behind every hit, and report what you found. Verified by inspection.
- **A developer's own tooling.** An editor, a CI job outside this repository, or a shell history can still open `Dataphor.sln`. That is what the migration-notes entry is for; it is not a reason to keep the file.
- **The `.slnx` is the only solution left, so a tool that scans for `*.sln` finds nothing.** Check that no script in `tools/` or `.github/workflows/` globs for `*.sln` rather than naming the file. Verified by inspection.
- **Documentation links.** Editing `docs/modernization-plan.md` and `docs/migration-notes/building-from-source.md` can break an anchor another page links to. Run the link checker named in `.github/workflows/docs.yml`.
- **`legacy/` staying untouched is a decision, not an omission.** If a future reader greps for `packages.config` and finds twelve, the plan row must already explain why they are there. That is the one thing in this ticket that goes wrong by being left unsaid.

## Tests

No new test. Deleting a file that no build reads changes no behaviour, and the proof is that `dotnet build Dataphor.slnx` and the suite are unaffected. A test asserting the file is absent would pin the deletion rather than any behaviour.

## TODO

- Grep the tree for `Dataphor.sln` as a whole word (so `Dataphor.slnx` does not mask it), outside `legacy/`, `artifacts/` and `tickets/`. Expect only the three prose records; report anything else before proceeding.
- Delete `Dataphor.sln`.
- Update `AGENTS.md`'s *Build and test* text, `docs/modernization-plan.md:180` and the WS1 row at `docs/modernization-plan.md:245`, the last of these stating that `legacy/` is left alone and why.
- Add the migration-notes entry to `docs/migration-notes/building-from-source.md` with `Look for: Dataphor.sln`, and decide whether the existing reorganization entry needs amending. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Confirm no script in `tools/` or `.github/workflows/` globs `*.sln`.
- Preserve each edited file's line endings, indentation and byte-order-mark state.
- Build (`dotnet build Dataphor.slnx`) and run the documentation link checker from `.github/workflows/docs.yml`. No test filters are needed beyond the build; say so in the handoff.
