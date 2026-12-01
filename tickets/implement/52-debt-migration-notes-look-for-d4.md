description: Fill in the search-words field for the first half of the entries about the D4 language, the catalog and libraries in the list of changes existing applications will notice, and record which page each one belongs on.
prereq: debt-migration-notes-look-for-platform
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## Scope

The first **35 entries** of the `## D4, catalog and libraries` section of `docs/migration-notes.md` whose `Look for` cell is still empty, in the order they appear. The section holds 69 entries and 14,465 words (measured 2026-11-30) - the longest in the record and the one an application is most likely to match - so it is filled by two tickets; `debt-migration-notes-look-for-d4-rest` takes the remainder.

Scope is defined by state, not by line number: `python tools/docs-migration-notes/check_notes.py` lists the empty cells, and `look_for_candidates.py` prints each entry's backtick-quoted tokens to curate from. The cell format, the `nothing literal - …` form and the declared page set are in `tools/docs-migration-notes/README.md`; read it before starting rather than re-deriving the rules.

## What this half holds

The section opens with the removed `Connection.SQLCEConnection` class, distributed transactions, application-transaction operators, the parked FHIR, CQF and PHINVADS libraries and the parked and restored devices and connections, the SQL Server and PostgreSQL devices and their drivers, Unicode string parameters, the test libraries that no longer create a device, catalog-store locking and error 130103, transaction rollback of catalog changes, `SetObjectOwner` and `SetRightOwner`, rights visibility across sessions, the in-memory device under concurrent access, the System library's version, library assembly dependencies, and the D4 emitter and parser output.

These are the entries that spread widest across the declared pages. Expect `d4-language.md` (operators, class names, emitter and parser output, error codes), `d4-transactions.md` (transactions, application transactions, rights and ownership), `catalog-and-libraries.md` (the store, `.d4l`, library versions and assemblies) and `devices-and-connections.md` (every device and connection entry). Judge each entry on the artifact an application would be searched for: a D4 class name an application writes in a `create device` statement is `devices-and-connections.md`, and an error code an application's handler tests is `d4-language.md`.

## Edge cases & interactions

- **D4 class names are the highest-value search words in the whole record**, because an application's D4 contains them literally - `Connection.SQLCEConnection`, `PostgreSQLDevice.PostgreSQLDevice`, `ODBCConnection.ODBCConnection`, the `FHIR.`, `CQF.` and `PHINVADS.` prefixes, `System.RedefineNode`. Where an entry names a class prefix rather than a class, the prefix is the search word and should be marked as a prefix so a reader greps for it as one.
- **Error codes are search words even when written as bare numbers.** This section carries several (`130103`, `113177`, `113251`, `113252`, `125111`, `104137`, `113196`). An application that tests an error code has the number in it. Put the number in the cell; do not paraphrase it as a message.
- **An entry that is a behaviour change with no new name.** Much of this section is "X now does Y where it used to do Z" over existing operators - a table assignment evaluating its source once, a cursor loop, row equality. The search word is the D4 construct an application would contain (`:=` over a table variable is not greppable; the operator name usually is). Where there is genuinely nothing to grep, use the `nothing literal` form and say what a reader should look for instead - a pattern in their D4, a behaviour to test - rather than listing an engine type an application never names.
- **Do not confuse the device's D4 class name with the driver's CLR name.** `Microsoft.Data.SqlClient` and `Npgsql` belong in an extension's project file, not in an application's D4; they are search words for `extensions-platform.md` entries, and an entry about the device itself should lead with the D4 class name.
- **Do not edit any existing cell.** Only the `Look for` cell is written; changing a `Change` cell changes its `pages.tsv` key.
- **Leave the second half alone**, so that the next ticket's "first N empty cells" scope is exactly the remainder.
- **Line endings.** CRLF working copy, LF index, no byte-order mark. Check with `git diff --stat` that only the rows touched changed.

## TODO

- Read `tools/docs-migration-notes/README.md` for the cell format and the declared page set.
- Run `check_notes.py` to list this section's empty cells, and `look_for_candidates.py` for its candidate tokens.
- Fill the `Look for` cell for the first 35 empty entries of the section, and add a `pages.tsv` line for each.
- Run `check_notes.py` again: 34 empty cells left in this section, every filled entry keyed and assigned to a declared page, and note the per-page word totals it reports - this is the half most likely to push a page towards the 4,000-word limit.
- Run `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py`; both should be clean and unchanged.
- In the handoff: the count filled, how many used the `nothing literal` form, the page distribution, the per-page totals, and any entry that fitted none of the fourteen declared pages.
