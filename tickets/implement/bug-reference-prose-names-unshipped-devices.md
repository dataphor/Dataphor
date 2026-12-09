description: Several published pages still describe database support for Oracle and DB2 that this release does not ship, and the lists of what it does ship never mention PostgreSQL, which is one of its two databases.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/reference/libraries/SQLDevice.md, docs/reference/libraries/SimpleDevice.md, docs/reference/libraries/README.md, docs/reference/libraries/PGSQLDevice.md, docs/developers-guide/devices.md, docs/developers-guide/dataphor-product-anatomy.md, docs/users-guide/tutorial-movie-rental.md, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/Connection/Source/Register.cs
repro: verified
----
## What is wrong

The published pages were converted from the 2007 documentation, which described a product shipping database support for Microsoft SQL Server, Oracle, DB2 and SAS. This release ships **Microsoft SQL Server and PostgreSQL** (`libraries/` holds `MSSQLDevice` and `PGSQLDevice`; the Oracle, Microsoft-Oracle, SAS and ADO libraries are parked under `legacy/libraries/` and not built, and DB2 is not in the tree at all). Sentences carried over from that text name devices nobody can load, and nowhere do the lists of what *is* available mention PostgreSQL.

The prereq `docs-remove-old-sources` has landed: `legacy/Documentation/` and `tools/docs-convert/` are gone, so every page under `docs/` is now an ordinary Markdown file. There is no converter to rerun and nothing to regenerate — these are plain edits.

### The false statements, each read in the tree

| Where | What it says | Why it is wrong |
|---|---|---|
| `docs/reference/libraries/SQLDevice.md`, *Settings*, lines 38-42 | "For a list of additional settings available for specific SQL devices see:" then a working link to MSSQL settings, then **Oracle device settings** and **DB2 device settings** as plain text | Neither page exists, and a reader cannot tell this from a broken link. **No PostgreSQL bullet at all** — see below. |
| `docs/reference/libraries/SimpleDevice.md`, line 27 | *See Also* lists `SQLDevice`, `MSSQLDevice`, `OracleDevice`, `DB2Device` separated by escaped pipes, the last two as plain text | Names two pages that do not and will not exist. |
| `docs/developers-guide/devices.md`, *Available Devices*, lines 22-26 | Lists **Oracle** ("provides full integration with the Oracle database system") and **DB2** ("full integration with the IBM DB2 Universal DBMS … also IBM DB2/400") as devices the server provides | Neither device is built. PostgreSQL, which is, is absent from the list. |
| `docs/developers-guide/devices.md`, *SQL Connectivity* table, lines 104-111 | Six rows of connection classes | Three name parked libraries (`ADOConnection.ADOConnection`, `MSOracleConnection.OracleConnection`, `DB2Connection.DB2Connection`); two of the remaining three are **written under the wrong library** — see the next section; and PostgreSQL's is missing. |
| `docs/developers-guide/dataphor-product-anatomy.md`, line 155 | "A view can be defined which joins the data from a Microsoft SQL Server and an Oracle Server" | The illustration of cross-device transparency cannot be built as written. One clause. |
| `docs/users-guide/tutorial-movie-rental.md`, line 74 | "For production use, a persistent device such as MSSQL, Oracle, SAS, DB2, or AS400 is used." | Three of the five never shipped in this release and AS400 was the DB2 device's `Product` setting, not a device. |
| `docs/reference/libraries/README.md`, line 37 | A paragraph explaining that the two sentences above are stale 2007 text left as they stand | Stops being true once they are fixed. |

### The connectivity table's class names are wrong independently of this

Read off the registration code, not inferred. `libraries/Connection/Source/Register.cs` registers its classes under the namespace `Connection`:

| What the page says | What `GetClasses()` actually registers |
|---|---|
| `SQLDevice.MSSQLConnection` | `Connection.MSSQLConnection` |
| `SQLDevice.OLEDBConnection` | `Connection.OLEDBConnection` |
| *(absent)* | `PostgreSQLConnection.PostgreSQLConnection` (`libraries/PGSQLConnection/Source/Register.cs`) |
| `ODBCConnection.ODBCConnection` | `ODBCConnection.ODBCConnection` — correct |

`libraries/SQLDevice/Source/.../Register.cs` reflects over instruction nodes, conveyors, device operators and device scalar types only; it registers no connection class, so `SQLDevice.MSSQLConnection` resolves to nothing. A reader who copies it into a `ConnectionClass` attribute gets a class-not-found failure. Fixing those two cells is the same edit as rewriting the table, so it belongs here rather than in its own ticket. `docs/reference/libraries/README.md` already records the namespace rule these names follow ("it is the library's own name for every library but `PGSQLConnection` … and `PGSQLDevice`").

### The half that costs a reader real time: no PostgreSQL settings

`docs/reference/libraries/SQLDevice.md` is the page a reader goes to for "what settings does my device accept", and it offers them nothing for one of the two shipped databases. `docs/reference/libraries/PGSQLDevice.md` has no *Settings* section; it says only "Its settings are those of the generic SQL device", which is not true — the device adds eight of its own.

Read from `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs` (public settable properties beyond the ones `SQLDevice` already documents, with the defaults in the field initialisers):

| Attribute | Type | Default | Meaning |
|---|---|---|---|
| `Server` | string | `127.0.0.1` | Host name or address of the PostgreSQL server. |
| `Port` | string | `5432` | Port the server listens on. |
| `Database` | string | `postgres` | Database to connect to. |
| `SearchPath` | string | *(none)* | Schema search path to set on each connection. |
| `MajorVersion` | integer | `9` | Assumed major version of the target server. |
| `ShouldDetermineVersion` | boolean | `False` | Whether to read the version from the server instead of using `MajorVersion`. |
| `ShouldEnsureDatabase` | boolean | `True` | Whether to create the database if it does not exist. |
| `ShouldEnsureOperators` | boolean | `True` | Whether to create the engine's support operators on the target if they are absent. |

`_shouldReconcileRowGUIDCol` is a field with **no** public property, so it is not a settable attribute — do not list it. Note the `TODO` beside `_majorVersion` in the source: the field holds one integer where PostgreSQL's file-format-significant version is two (9.4, not 9). Describe what the setting does; do not promise more precision than it has.

The device's settings go on **`PGSQLDevice.md`** (the page that owns the device), reached from the SQLDevice bullet list, so the shape matches the MSSQL pair: `MSSQLDevice.md` carries a device-specific table and then repeats the generic table, and `SQLDevice.md#settings` links to it.

## What this ticket does not cover

- **The vendor-website sentences.** `docs/developers-guide/devices.md` around line 33 ("Check the Alphora website…", "Dataphor Device Development Kit, available from the Alphora website") and `docs/users-guide/tutorial-movie-rental.md` line 72 (a download link) are owned by `tickets/backlog/debt-documentation-still-sends-readers-to-the-vendor`, which calls them a decision rather than an edit. They sit within a line or two of sentences this ticket does change — **leave them exactly as they are**, including the surrounding paragraph's wording, so that ticket still finds what it described.
- **Broken D4 examples and wrong class or property names in the guide.** `bug-guide-examples-contradict-the-engine` owns those, on a disjoint set of files.
- **Mislabeled code fences.** Two blocks on `SQLDevice.md` (lines 406 and 413) are fenced ```` ```d4 ```` but hold generated SQL and a result table. Listed in `debt-doc-d4-examples-are-unchecked`; do not fix them here, so that ticket's worklist stays accurate.
- **The SQL dialect survey.** `docs/developers-guide/d4-comparison-with-sql.md`'s *Vendor Dialects* section has *Oracle SQL* and *DB2 SQL* subsections. That section says plainly it "discusses a few of the more pervasive implementations" of SQL and claims no device for any of them, so nothing in it is false. **Leave it.** (That PostgreSQL's dialect is missing from the survey is a gap, not an untruth; worth a sentence in the handoff, not an edit here.)
- **`docs/architecture/devices.md` and `docs/architecture/what-is-alive.md`** already describe the Oracle, ADO and SAS libraries correctly, as parked under `legacy/libraries/` and not built. Do not touch them.
- **`docs/reference/compiler-defines.md`** records `USEADOCONNECTION` and `USESQLOLEDB` as compiler defines present in the MSSQLDevice sources. That is a true statement about the source tree, not a claim of shipped support. Leave it.

## Expected behaviour

Every sentence in the reference and the guides names something a reader of this release can actually load, every list that enumerates the available devices or connection classes includes PostgreSQL, and a reader who wants to know what a PostgreSQL device accepts can find it from the SQLDevice settings page in one hop.

## No migration note, and no test

Nothing here changes a compatibility surface: no D4 semantics, class name, file format, error code or contract shape moves. An application, deployment script or C# extension cannot read a page under `docs/`, so there is no `docs/migration-notes/` entry to add. There is also no reproduction to write — the defect is prose, and the facts it should state were read out of the registration code and the device source named in `files:`.

The class names this ticket writes into `devices.md` were verified against a running engine: 988 `System.*` class strings in D4 code blocks across `docs/` were checked against the 1,091 classes the System library registers, and only four do not resolve — all four belong to `bug-guide-examples-contradict-the-engine`, none to this ticket's files. The method is recorded in `debt-doc-d4-examples-are-unchecked`.

## TODO

- Rewrite `docs/reference/libraries/SQLDevice.md`'s *Settings* bullet list: keep the MSSQL link, drop the Oracle and DB2 bullets, add a PostgreSQL bullet pointing at the new settings section on `PGSQLDevice.md`. Check the introducing sentence still reads correctly with two bullets. Also fix "settings available for all SQL devices, e.g. MSSQL, Oracle, etc." in the paragraph below it (the same sentence appears on `MSSQLDevice.md` line 105 — fix both).
- Add a *Settings* section to `docs/reference/libraries/PGSQLDevice.md` with the eight device-specific attributes from the table above, following the shape `MSSQLDevice.md` uses (device-specific table, then the generic SQL-device table or a link to it). Replace the page's "Its settings are those of the generic SQL device" sentence, which this makes false.
- Fix `docs/reference/libraries/SimpleDevice.md`'s *See Also* line: drop `OracleDevice` and `DB2Device`.
- Rewrite `docs/developers-guide/devices.md`'s *Available Devices* list: drop the Oracle and DB2 entries, add PostgreSQL. Keep Memory, Simple, Microsoft SQL Server and Generic SQL. Leave the two vendor-website sentences that follow untouched.
- Rewrite that page's *SQL Connectivity* table: drop the ADO, Microsoft-Oracle and DB2 rows, correct `SQLDevice.MSSQLConnection` → `Connection.MSSQLConnection` and `SQLDevice.OLEDBConnection` → `Connection.OLEDBConnection`, and add `PostgreSQLConnection.PostgreSQLConnection`. Check the sentence introducing it ("as of the preparation of this document. More may be made available in the future") still reads sensibly.
- Fix the one clause in `docs/developers-guide/dataphor-product-anatomy.md` line 155.
- Fix the device list in `docs/users-guide/tutorial-movie-rental.md` line 74, leaving line 72 alone.
- Delete the now-false paragraph at `docs/reference/libraries/README.md` line 37 — or rewrite it to say only what stays true: that the 2007 reference had chapters for five libraries this release does not ship, and that those chapters are not published. Drop the apology for the two sentences.
- Grep `docs/reference/`, `docs/developers-guide/` and `docs/users-guide/` once more for `Oracle`, `DB2`, `SAS`, `AS400`, `ADO` and `Sybase` and confirm every remaining hit is one of the deliberate exclusions listed above.
- `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py` both clean. Build is not affected, but run `dotnet build Dataphor.slnx` once since the project requires it.
