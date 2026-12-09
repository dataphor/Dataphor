description: Several published pages described database support for Oracle and DB2 that this release does not ship, and the lists of what it does ship never mentioned PostgreSQL; the prose now names only what a reader can actually load, and PostgreSQL's device settings are documented.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/reference/libraries/SQLDevice.md, docs/reference/libraries/MSSQLDevice.md, docs/reference/libraries/SimpleDevice.md, docs/reference/libraries/PGSQLDevice.md, docs/reference/libraries/README.md, docs/reference/libraries/System.Integration.md, docs/developers-guide/devices.md, docs/developers-guide/dataphor-product-anatomy.md, docs/users-guide/tutorial-movie-rental.md
repro: verified
----
## What landed

Prose-only. Nine Markdown pages under `docs/` changed; no code, no test, no migration note. The facts written in were read out of the registration code and the device source, not inferred.

### The false statements, each as fixed

| Where | Before | After |
|---|---|---|
| `docs/reference/libraries/SQLDevice.md` *Settings* bullet list | MSSQL link, then "Oracle device settings" and "DB2 device settings" as plain text | MSSQL link and a new `[PostgreSQL device settings](PGSQLDevice.md#settings)` link; the two dead bullets are gone |
| `SQLDevice.md` and `MSSQLDevice.md`, the sentence above the generic settings table | "settings available for all SQL devices, e.g. MSSQL, Oracle, etc." | "…e.g. MSSQL and PostgreSQL." (`e.g.` kept deliberately: the Generic SQL device and any custom SQL device inherit the same table) |
| `docs/reference/libraries/PGSQLDevice.md` | "Its settings are those of the generic SQL device" and no *Settings* section | A `## Documentation` / `### Settings` section with the eight device-specific attributes, and the intro sentence rewritten to say the device accepts the generic settings plus eight of its own |
| `docs/reference/libraries/SimpleDevice.md` *See Also* | `… \| OracleDevice \| DB2Device` | `… \| [PGSQLDevice](PGSQLDevice.md)` |
| `docs/developers-guide/devices.md` *Available Devices* | Oracle and DB2 entries | One PostgreSQL entry; Memory, Simple, Microsoft SQL Server and Generic SQL untouched |
| `devices.md` *SQL Connectivity* table | Six rows, three naming parked libraries, two with class names that resolve to nothing | Four rows: `Connection.MSSQLConnection`, `Connection.OLEDBConnection`, `ODBCConnection.ODBCConnection`, `PostgreSQLConnection.PostgreSQLConnection` |
| `devices.md`, the sentence introducing that table | "the available implementations as of the preparation of this document" | "the implementations this release provides" |
| `docs/developers-guide/dataphor-product-anatomy.md` line 155 | "joins the data from a Microsoft SQL Server and an Oracle Server" | "…and a PostgreSQL server" |
| `docs/users-guide/tutorial-movie-rental.md` line 74 | "a persistent device such as MSSQL, Oracle, SAS, DB2, or AS400" | "a persistent device such as MSSQL or PostgreSQL" |
| `docs/reference/libraries/README.md` | A paragraph apologising for the two stale sentences above, plus "The first four are parked under `legacy/libraries/`" where the first four of its own list included DB2 | Rewritten to say only what stays true: five chapters are not published, four of those libraries are parked and not built, DB2 is gone from the tree, and the sentences that pointed at them now name what this release ships. The list order was corrected so "the first four" are in fact the four parked ones (ADO, Microsoft Oracle, Oracle, SAS) |

### Where the class names came from

Read off `GetClasses()`, not inferred:

- `libraries/Connection/Source/Register.cs` — `D4ClassDefinitionNameSpace = "Connection"`, registering `MSSQLConnection`, `OLEDBConnection`, `ClearAllPoolsNode`. So the old `SQLDevice.MSSQLConnection` / `SQLDevice.OLEDBConnection` cells named classes that resolve to nothing.
- `libraries/PGSQLConnection/Source/Register.cs` — `"PostgreSQLConnection"`, registering `PostgreSQLConnection`.
- `libraries/ODBCConnection/Source/Register.cs` — `"ODBCConnection"`, registering `ODBCConnection`; that row was already right and is unchanged.

The PostgreSQL row's technology cell says "Npgsql, the ADO.NET provider for PostgreSQL" — `libraries/PGSQLConnection/Source/PostgreSQLCommand.cs` uses `Npgsql`/`NpgsqlParameter` directly.

### The eight PostgreSQL settings, and the two judgement calls in them

Every row was read from `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs`: public settable property, with the default taken from the field initialiser. `_shouldReconcileRowGUIDCol` has no public property and is **not** listed. The table follows `MSSQLDevice.md`'s register — defaults folded into the Meaning cell as "The default value for this attribute is …" rather than given a column of their own — so the two device pages read alike. It is a Markdown pipe table, not the converted HTML the MSSQL page carries, because `PGSQLDevice.md` is a hand-written page in Markdown throughout; `true | false` is written "`true` or `false`" because a bare pipe would break the cell.

Two cells say more than the source's own names do, and a reviewer should weigh both:

- **`MajorVersion`** — "nothing in this release reads it to vary the SQL the device emits". Measured: `grep -rn "MajorVersion" libraries/ src/ --include=*.cs` outside `legacy/` returns exactly two hits, the property declarations in `PostgreSQLDevice.cs` and `MSSQLDevice.cs`. Nothing reads either. The cell also states the single-integer limit the source's `TODO` describes (distinguishes 9 from 10, not 9.4 from 9.6) without reproducing the `TODO` itself. If you think a reference page should not report an absence of effect, that sentence is the one to cut.
- **`SearchPath`** — "passed through to the driver as a connection parameter rather than issued as a statement". `PostgreSQLDeviceSession.cs:50` adds a `SearchPath` tag, `PostgreSQLConnectionStringBuilder` maps it to itself, and `SQLDevice.TagsToString` builds the connection string from it. There is no `SET search_path` anywhere in the device.

### Two edits beyond the ticket's TODO list

Both are stated plainly so they can be reverted cheaply if you disagree:

- **`SimpleDevice.md`'s *See Also* gained `[PGSQLDevice](PGSQLDevice.md)`.** The TODO said only "drop `OracleDevice` and `DB2Device`". Adding it follows the ticket's expected behaviour ("every list that enumerates the available devices … includes PostgreSQL"), and the list is otherwise one link short of the shipped set.
- **`docs/reference/libraries/System.Integration.md` line 166** said `CopyTables` can import "for example from Oracle to MS-SQL" — the same defect in a file the ticket's `files:` did not name. One clause, now "from PostgreSQL to Microsoft SQL Server". Met along the way, fixed in place. (The sentence before it has a typo, "from on device to another", left alone as not this ticket's.)

## How to validate

Three checks, all run and clean on this tree:

- `python tools/docs-link-check/check_links.py docs` → `557 files scanned, 4202 links checked, 0 errors, 0 pending, 18 external`. This is the check that matters most here: the checker resolves heading anchors (`check_links.py:584`, `file_anchors`), so it is what proves the new `SQLDevice.md` → `PGSQLDevice.md#settings` bullet lands on a real section rather than becoming the next generation of the broken reference this ticket removed.
- `python tools/docs-size-check/check_size.py` → `49 files checked, 0 over the limit`. Nothing this ticket touched is under the capped sets, so this is only a guard.
- `python tools/docs-migration-notes/check_notes.py` → `293 entries on 25 pages, 0 errors`. Run as insurance; no entry was added, because a page under `docs/` is not something an application, deployment script or C# extension can read.
- `dotnet build Dataphor.slnx` → `0 Error(s)`, 203 warnings, all pre-existing WinForms/NUnit obsolescence noise. Run because the project requires it, not because prose could break it.

**No tests were added or run, and none were owed.** No subsystem behaviour was ported, re-hosted or changed, so the project's characterization-test rule does not bite, and the defect was prose rather than something reproducible in D4. There are no existing tests over `docs/` prose for a targeted run to select; the three checker scripts above are the whole safety net these files have.

To check the substance by hand rather than by script: open `docs/reference/libraries/SQLDevice.md#settings`, follow the PostgreSQL bullet, and confirm a reader lands on eight attributes in one hop — that round trip is the half of the ticket that was costing a reader real time. Then read the four connectivity rows against the three `Register.cs` files listed above.

The grep the TODO asked for was re-run: `grep -rn "Oracle\|DB2\|SAS\|AS400\|ADO\|Sybase" docs/reference/ docs/developers-guide/ docs/users-guide/`. Every remaining hit is a deliberate exclusion or a true statement; the list is in the next section.

## What was deliberately left alone

A reviewer re-running the grep will see all of these. Each is either owned by another open ticket or is a true statement about SQL systems generally rather than a claim of shipped support.

- **The vendor-website sentences** — `docs/developers-guide/devices.md` ("Check the Alphora website…", "Dataphor Device Development Kit, available from the Alphora website") and `docs/users-guide/tutorial-movie-rental.md` line 72's download link. Owned by `backlog/debt-documentation-still-sends-readers-to-the-vendor`, which calls them a decision. They sit a line or two from sentences this ticket did change, and their surrounding wording is byte-identical so that ticket still finds what it described.
- **`docs/developers-guide/d4-comparison-with-sql.md`** *Vendor Dialects* — its *Oracle SQL* and *DB2 SQL* subsections survey SQL dialects and claim no device for any of them. Untouched per the ticket.
- **`SQLDevice.md:134` and `MSSQLDevice.md:196`** — the `Schema` setting's cell: "typically used to specify the current schema in systems such as Oracle and DB2, or the current owner in systems such as SQL Server and Sybase". Same category as the dialect survey: a true statement about what the word means in other vendors' systems.
- **`SQLDevice.md:263`** — "text in Microsoft SQL Server, CLOB on Oracle and DB2, etc." Same category.
- **`docs/reference/compiler-defines.md`** — `USEADOCONNECTION` and `USESQLOLEDB` are true statements about the MSSQLDevice sources. Explicitly excluded by the ticket. (`RESPECTREADONLY` on line 53 is a grep false positive: "reADOnly".)
- **`docs/reference/call-level-interface.md:5` and `docs/reference/data-access-components.md:24`** — "ADO.NET provider" there is Dataphor's own `DAE.Client.Provider`, not the parked ADO library.
- **The two mislabeled `d4` code fences on `SQLDevice.md`** (generated SQL and a result table) — listed in `debt-doc-d4-examples-are-unchecked`; left so that ticket's worklist stays accurate.
- **`docs/architecture/devices.md` and `docs/architecture/what-is-alive.md`** — already correct about the parked libraries.

## Known gaps

- **PostgreSQL is missing from the SQL dialect survey.** `d4-comparison-with-sql.md` has *Oracle SQL* and *DB2 SQL* subsections and none for PostgreSQL, one of the two shipped back ends. That is a gap rather than an untruth, so nothing was edited; it is not filed as a ticket either, because writing a dialect survey section is a scoped piece of authoring rather than a defect. Worth a reviewer's judgement on whether to file it.
- **`PGSQLDevice.md`'s *Settings* section links to the generic table rather than repeating it.** `MSSQLDevice.md` repeats the whole generic HTML table inline; this page links to `SQLDevice.md#settings` instead. The ticket allowed either ("the generic SQL-device table or a link to it"); the link was chosen to avoid a third copy of a 130-line converted HTML table. A reader now needs one hop for the generic settings where an MSSQL reader needs none.
- **The connectivity table lost its ADO row entirely.** `compiler-defines.md` records that `USEADOCONNECTION` can still be compiled into the MSSQL device, so an ADO connection class is reachable by rebuilding — but not in a shipped build, and `ADOConnection` lives under `legacy/libraries/`. Dropping the row was judged right for a guide describing what this release provides; the compiler-defines page keeps the fact for anyone rebuilding.
- **Nothing was verified against a running engine for this ticket.** The class names in the connectivity table were read from `Register.cs`; the live-engine sweep quoted in the source ticket (988 `System.*` class strings checked against the 1,091 the System library registers) was prior work and covered none of the connection classes written here, since those are device attributes rather than `System.*` names in D4 blocks. Checking `Connection.MSSQLConnection` and `PostgreSQLConnection.PostgreSQLConnection` resolve in a live catalog would be a stronger confirmation than reading the registration code.
