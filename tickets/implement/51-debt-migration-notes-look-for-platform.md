description: Fill in the search-words field for the thirty-six entries about platform and deployment in the list of changes existing applications will notice, and record which page each one belongs on.
prereq: debt-migration-notes-look-for-column
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## Scope

The `## Platform and deployment` section of `docs/migration-notes.md`: **36 entries, 5,512 words** (measured 2026-11-30). For each entry, write its `Look for` cell and record its target page in `tools/docs-migration-notes/pages.tsv`.

Scope is defined by state, not by line number, so it stays correct however the document moves meanwhile: **every entry under that heading whose `Look for` cell is still empty.** `python tools/docs-migration-notes/check_notes.py` lists them, and `look_for_candidates.py` prints each entry's backtick-quoted tokens as the candidate list to curate from. Both tools, the cell format and the declared page set are described in `tools/docs-migration-notes/README.md`, written by `debt-migration-notes-look-for-column`; read it before starting rather than re-deriving the rules.

## What this section holds

From a read of the entry openings: the new `dataphor` command-line program and its command groups, `D4Runner.exe` being unchanged, .NET 10 and client/server version pairing, the SQLite catalog store and its write-ahead-log and busy-timeout behaviour, the removed web and Silverlight clients and the settings that served them, the SQL Server and PostgreSQL catalog stores, Windows service registration, the two host executables and their missing configuration files, garbage-collection settings, the versioned instance folder, secured connections and refused transport security, the `DATAPHOR_INSTANCE_DIRECTORY` and `DATAPHOR_ALIAS_DIRECTORY` environment variables, and connection keep-alive.

Those spread across four of the declared pages - mostly `deployment-and-hosting.md` and `command-line-tools.md`, with the catalog-store entries going to `catalog-and-libraries.md` and the removed-client and runtime-package entries to `extensions-platform.md`. Judge each entry on the artifact an application would be searched for, not on the subsystem that changed: the entry about the SQLite store's three files is a deployment fact, and the entry about `ServiceUtility` gaining a member is an extension fact even though it sits in this section today.

## Edge cases & interactions

- **An entry whose search words are settings, not code.** Several here are settings in `ServerConfigurations.config` or in a connection string (`AllowSilverlightClients`, `UseServiceConfiguration`, `BusyTimeout`, `requiresecureconnection`). A deployment contains those strings, so they are exactly right for the cell - and the cell should carry the setting name as the deployment spells it, not the C# property.
- **An entry whose only literal is an executable or file name.** `DAEServer.exe.config`, `DAEService.InstallLog`, `DAECatalog.sqlite` - a deployment script or an installer manifest contains these. Keep them.
- **Entries that changed nothing an application can search for.** "Everything runs on .NET 10", "clients and server must be the same major version", "string comparison is pinned to Windows NLS" have no literal. Use the documented `nothing literal - …` form and say how a reader tells instead; do not invent a plausible-looking symbol to fill the cell.
- **The two rows whose pipes were escaped by the previous ticket** are in this section (`dataphor server`, `dataphor d4 repl`). Do not re-escape or unescape them; the verifier fails if a row's cell count drifts.
- **Do not edit any existing cell.** Only the `Look for` cell is written. If an entry's `Change` text looks wrong, say so in the handoff; changing it would change its `pages.tsv` key.
- **Line endings.** CRLF working copy, LF index, no byte-order mark. Keep the edit to the rows touched; check with `git diff --stat`.

## TODO

- Read `tools/docs-migration-notes/README.md` for the cell format, the `nothing literal` form and the declared page set.
- Run `check_notes.py` to list this section's empty cells, and `look_for_candidates.py` for its candidate tokens.
- Fill the `Look for` cell for every entry in the section, and add a `pages.tsv` line for each.
- Run `check_notes.py` again: no empty cell left in this section, every entry keyed, every page declared, and note the per-page word totals it reports.
- Run `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py`; neither should change, and both should be clean.
- In the handoff: the count filled, how many used the `nothing literal` form, the page distribution, and any entry that fitted none of the fourteen declared pages.
