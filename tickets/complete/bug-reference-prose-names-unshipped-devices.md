description: Several published pages described database support for Oracle and DB2 that this release does not ship, and the lists of what it does ship never mentioned PostgreSQL; the prose now names only what a reader can actually load, and PostgreSQL's device settings are documented.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/reference/libraries/SQLDevice.md, docs/reference/libraries/MSSQLDevice.md, docs/reference/libraries/SimpleDevice.md, docs/reference/libraries/PGSQLDevice.md, docs/reference/libraries/README.md, docs/reference/libraries/System.Integration.md, docs/developers-guide/devices.md, docs/developers-guide/dataphor-product-anatomy.md, docs/users-guide/tutorial-movie-rental.md
repro: verified
----
## What landed

Prose only, across two commits: `ticket(implement): bug-reference-prose-names-unshipped-devices` and this review's own fixes. Eleven Markdown pages under `docs/` in total; no code, no test, no migration note. Every fact written in was read out of the registration code, the device sources or a running engine.

### The false statements, each as fixed

| Where | Before | After |
|---|---|---|
| `docs/reference/libraries/SQLDevice.md` *Settings* bullet list | MSSQL link, then "Oracle device settings" and "DB2 device settings" as plain text | MSSQL link and a new `[PostgreSQL device settings](PGSQLDevice.md#settings)` link; the two dead bullets are gone |
| `SQLDevice.md` and `MSSQLDevice.md`, the sentence above the generic settings table | "settings available for all SQL devices, e.g. MSSQL, Oracle, etc." | "…e.g. MSSQL and PostgreSQL." (`e.g.` kept deliberately: the Generic SQL device and any custom SQL device inherit the same table) |
| `docs/reference/libraries/PGSQLDevice.md` | "Its settings are those of the generic SQL device" and no *Settings* section | A `## Documentation` / `### Settings` section with the eight device-specific attributes, and the intro rewritten to say the device accepts the generic settings plus eight of its own |
| `docs/reference/libraries/SimpleDevice.md` *See Also* | `… \| OracleDevice \| DB2Device` | `… \| [PGSQLDevice](PGSQLDevice.md)` |
| `docs/developers-guide/devices.md` *Available Devices* | Oracle and DB2 entries | One PostgreSQL entry; Memory, Simple, Microsoft SQL Server and Generic SQL untouched |
| `devices.md` *SQL Connectivity* table | Six rows, three naming parked libraries, two with class names that resolve to nothing | Four rows: `Connection.MSSQLConnection`, `Connection.OLEDBConnection`, `ODBCConnection.ODBCConnection`, `PostgreSQLConnection.PostgreSQLConnection` |
| `devices.md`, the sentence introducing that table | "the available implementations as of the preparation of this document" | "the implementations this release provides" |
| `docs/developers-guide/dataphor-product-anatomy.md` | "joins the data from a Microsoft SQL Server and an Oracle Server" | "…and a PostgreSQL server" |
| `docs/users-guide/tutorial-movie-rental.md` | "a persistent device such as MSSQL, Oracle, SAS, DB2, or AS400" | "a persistent device such as MSSQL or PostgreSQL" |
| `docs/reference/libraries/System.Integration.md` | `CopyTables` can import "for example from Oracle to MS-SQL" | "from PostgreSQL to Microsoft SQL Server" (met along the way; the page was not in the ticket's `files:`) |
| `docs/reference/libraries/README.md` | A paragraph apologising for the two stale sentences above, plus "The first four are parked under `legacy/libraries/`" where the first four of its own list included DB2 | Rewritten to say only what stays true: five chapters are not published, four of those libraries are parked and not built, DB2 is gone from the tree, and the sentences that pointed at them now name what this release ships. The list order was corrected so "the first four" are in fact the four parked ones (ADO, Microsoft Oracle, Oracle, SAS) |

### Added by the review

| Where | Change |
|---|---|
| `docs/reference/libraries/MSSQLDevice.md` settings table | The attribute `ShoudEnsureOperators` — one letter short of `ShouldEnsureOperators` — corrected. A reader who copied it got `Class "MSSQLDevice" does not contain a property named "ShoudEnsureOperators"` |
| `docs/developers-guide/devices.md` *SQL Devices* | "devices designed to support various **commercial** SQL-based DBMSs" → "various SQL-based DBMSs". Before this ticket the shipped set it introduced was MSSQL, Oracle and DB2, all commercial; with PostgreSQL in that list the word had become wrong |
| `docs/reference/libraries/README.md` | The `PGSQLDevice` row of *The libraries* table now says the page carries the device's own settings, as the other device rows do; and the *Schema section* paragraph no longer claims the converted settings tables "are complete" — they are converted whole, which is not the same thing (see the findings below) |

### Where the class names came from

Read off `GetClasses()`, not inferred, and re-checked in this review:

- `libraries/Connection/Source/Register.cs` — `D4ClassDefinitionNameSpace = "Connection"`, registering `MSSQLConnection`, `OLEDBConnection`, `ClearAllPoolsNode`. So the old `SQLDevice.MSSQLConnection` / `SQLDevice.OLEDBConnection` cells named classes that resolve to nothing.
- `libraries/PGSQLConnection/Source/Register.cs` — `"PostgreSQLConnection"`, registering `PostgreSQLConnection`.
- `libraries/ODBCConnection/Source/Register.cs` — `"ODBCConnection"`, registering `ODBCConnection`; that row was already right and is unchanged.

All four rows are corroborated independently by `docs/architecture/devices.md`, which names the same three connection libraries and the same three NuGet-provider dependencies.

### The eight PostgreSQL settings

Every row was read from `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs`: public settable property, default from the field initialiser. The review re-derived the list mechanically and got exactly those eight — `Server`, `Port`, `Database`, `SearchPath`, `MajorVersion`, `ShouldDetermineVersion`, `ShouldEnsureDatabase`, `ShouldEnsureOperators` — with nothing missing and nothing invented. `_shouldReconcileRowGUIDCol` has no public property and is correctly absent. The table follows `MSSQLDevice.md`'s register, with defaults folded into the *Meaning* cell, so the two device pages read alike.

The implementer flagged two cells as judgement calls; both were checked and both stand. `MajorVersion`'s "nothing in this release reads it to vary the SQL the device emits" is true (two hits for the name across `libraries/` and `src/`, both property declarations, neither read) and is the kind of absence a reader needs in order not to set it hopefully. `SearchPath`'s "passed through to the driver as a connection parameter rather than issued as a statement" is confirmed by `PostgreSQLDeviceSession.cs:50` → `PostgreSQLConnectionStringBuilder` → `SQLDevice.TagsToString`, with no `SET search_path` anywhere in the device.

## How it was validated

- `python tools/docs-link-check/check_links.py docs` → `557 files scanned, 4202 links checked, 0 errors, 0 pending, 18 external`. This is the check that matters most: it resolves heading anchors, so it is what proves the new `SQLDevice.md` → `PGSQLDevice.md#settings` bullet lands on a real section rather than becoming the next generation of the broken reference this ticket removed.
- `python tools/docs-size-check/check_size.py` → `49 files checked, 0 over the limit`. A guard only; nothing this ticket touched is in a capped set.
- `python tools/docs-migration-notes/check_notes.py` → `293 entries on 25 pages, 0 errors`. No entry was added, and none was owed: a page under `docs/` is not something an application, a deployment script or a C# extension can read.
- `dotnet build Dataphor.slnx` → `0 Error(s)`, 203 warnings, all pre-existing WinForms/NUnit obsolescence noise.
- Two claims were checked against a running engine rather than by reading code, with `dataphor d4 run --in-process --library-directory <copy of artifacts/layout/debug/Libraries>`: that the misspelled MSSQL attribute fails as described, and that the unqualified `class "PostgreSQLDevice"` the PGSQLDevice page's examples use really does resolve (see the findings).

**No tests were added or run, and none were owed.** No subsystem behaviour was ported, re-hosted or changed, so the project's characterization-test rule does not bite, and the defect was prose rather than something reproducible in D4. There is no fixture over these pages for a targeted run to select: `ReferenceSignatureGoldenTest` is the only test that reads the reference, and it is scoped to `docs/reference/system-library`, which this ticket does not touch. The three checker scripts above are the whole safety net these files have — which is itself a finding, below.

## Review findings

Read the implement diff first, then verified each new fact against the source it was read from, re-ran the ticket's own exclusion grep, and checked the pages the change arguably should also have touched.

**Fixed in this pass (three, all minor).** The misspelled `ShoudEnsureOperators`, the now-wrong word "commercial", and the two `README.md` sentences — all three are in the table above. The first was verified failing against a running engine before it was changed; it is the only misspelling in the four device settings tables (`grep -rn "Shoud" docs/` is clean now).

**Filed as a ticket (one).** `tickets/backlog/debt-device-settings-tables-are-unchecked` — nothing compares a device's documented settings with the settings the device class actually has, and they have drifted. Measured: `SQLDevice.md` omits three attributes the class accepts (`CommandTimeout`, `MaxIdentifierLength`, `SupportsOrderByNullsFirstLast`), `MSSQLDevice.md` omits three (`IsAccess`, `MajorVersion`, `ShouldReconcileRowGUIDCol`), and `PGSQLDevice.md` and `SimpleDevice.md` are exact. Filed at the guard rung rather than as six missing rows, because the rows are what a check would make stay right: the engine sets every attribute by reflection (`ClassLoader.SetProperty`), so a name the page gets wrong is a hard error at device start and a name it omits is a capability no reader can discover. This ticket's own new table is the correct one of the four, so the finding is about the 2007 conversions, not about what landed here.

**Recorded as evidence on an existing ticket (one).** `tickets/backlog/debt-doc-d4-examples-are-unchecked` has an open design question — whether its class-name check should compare literally against registered names or load every library first. The answer is in this ticket's pages: `PGSQLDevice.md` writes `class "PostgreSQLDevice"` where the registered name is `PostgreSQLDevice.PostgreSQLDevice`, and `SQLDevice.md` and `System.Diagnostics.IsSupported.md` write `class "MSSQLDevice"` the same way. All of them work, because `ClassLoader.Classes` is a `Schema.Objects` and an unqualified name resolves to a qualified one by its last component — verified by running the page's example through the in-process engine, where the unqualified form built a real PostgreSQL device and failed only at the database login, while an absent name fails much earlier with *Class alias "…" not found*. An exact-string check would have reported three correct pages as broken. Appended there as a note; no new ticket, because that ticket already owns the check.

**Checked and found correct, no action (five).** The four connectivity rows against the three `Register.cs` files and against `docs/architecture/devices.md`. The eight PostgreSQL settings against the device class, derived independently. The `README.md` claim that four of the five unpublished libraries are parked and DB2 is gone, against `legacy/libraries/` and a tree-wide search for the name. `docs/architecture/what-is-alive.md`, which lists "PGSQL device and connection" under *working, lightly used* and so does not contradict the new prose. And the generic settings table's defaults, which looked like a problem — both SQL devices override `IsOrderByInContext`, `UseParametersForCursors` and `ShouldNormalizeWhitespace` in their constructors — until the table turned out to say "The default is set appropriately by each device" on exactly those rows.

**Checked and deliberately left (one).** `devices.md` calls the PostgreSQL device "full integration with the PostgreSQL database system", which is the formula the page uses for every SQL device, while `docs/users-guide/dataphor-service.md#which-postgresql-versions-work` records three families of case that still fail against a PostgreSQL server. That is not a contradiction worth editing: the users' guide owns the measured record, the same formula is used for the SQL Server device which has its own open defects, and rewording one entry of a 2007 list to hedge would make the list inconsistent rather than more honest.

**Conditional concerns parked as tripwires: none.** Nothing in this change is of the "fine now, becomes work if X grows" shape — it is prose, with no data structure, loop or resource in it to scale badly.

**Accepted tradeoffs re-opened: none.** No `NOTE:` at any site this ticket touched records a declined finding, and the one open decision near its edits — the vendor-website sentences that `tickets/backlog/debt-documentation-still-sends-readers-to-the-vendor` owns — was correctly left alone. That ticket's line numbers were re-measured against the edited pages and still hold (`devices.md` around line 30, `tutorial-movie-rental.md` line 72), so it still finds what it describes.

**Source hygiene.** No code, so no file-size or comment-narration findings. Each edited file kept its own line endings and byte-order-mark state; `MSSQLDevice.md` is LF without a mark and was edited byte-wise to keep it that way.

**The implementer's own stated gaps, re-judged.** Three were listed and all three were left as they are. *PostgreSQL is missing from the SQL dialect survey* on `d4-comparison-with-sql.md` — a gap, not an untruth, and writing a dialect section is authoring work rather than a defect; still worth a human's judgement on whether to commission it. *`PGSQLDevice.md` links to the generic settings table rather than repeating it* — the ticket allowed either, and one hop is better than a third copy of a 130-line converted HTML table. *The connectivity table lost its ADO row* — right for a table that now says it lists what this release provides, and `docs/reference/compiler-defines.md` keeps the fact that `USEADOCONNECTION` can still be compiled in.
