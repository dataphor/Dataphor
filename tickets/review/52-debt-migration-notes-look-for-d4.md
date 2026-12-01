description: Review the search-words field just filled in for the first 35 entries about the D4 language, the catalog and libraries in the list of changes existing applications will notice, and the page each was assigned to.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
## What landed

The `Look for` cell of the **first 35 entries** of the `## D4, catalog and libraries` section of `docs/migration-notes.md` (lines 52-86 as they now stand), and a `pages.tsv` line for each. Nothing else changed: 35 rows touched, 35 lines appended, no `Change` or `What to do` cell edited, no new file, no code.

```
docs/migration-notes.md              35 +  35 -   (one line per row, the third cell only)
tools/docs-migration-notes/pages.tsv 35 +   0 -
```

Counts: **35 cells filled, 2 of them using the `nothing literal - …` form** (entry 19, the catalog-store write lock; entry 30, the parse tree of `for` and `try ... commit`). **No entry fitted none of the fourteen declared pages** — no page needs to be added.

## Page distribution of the 35

| Page | Entries from this half |
|---|---|
| `devices-and-connections.md` | 9 — SQLCE, the removed devices, the parked devices, ODBC/OLEDB, PostgreSQL ×2, SQL Server ×3 |
| `d4-transactions.md` | 10 — DTC, the application-transaction operators ×3, `Browse` rollback, ownership and rights ×3, the in-memory device under concurrency, `alter server` rollback |
| `d4-language.md` | 9 — `System.Processes` limits, the parked library class prefixes, operator source text, error 130103, server-link secure tags, the emitter ×2, `drop`/`alter server`, memory-device index use |
| `catalog-and-libraries.md` | 5 — the two test libraries, the store write lock, the System library's version, library assembly dependencies |
| `d4-values.md` | 1 — the table assignment that evaluates its source once |
| `extensions-engine.md` | 1 — the `for` / `try ... commit` parse tree |

## Per-page word totals after this half

`check_notes.py` reports, with the limit at 4,000: `building-from-source.md` 1509 (11 entries), `catalog-and-libraries.md` 1471 (9), `command-line-tools.md` 2189 (7), `d4-language.md` 1573 (9), `d4-transactions.md` 1320 (10), `d4-values.md` 242 (1), `deployment-and-hosting.md` 1916 (16), `devices-and-connections.md` 1667 (9), `extensions-client-and-protocol.md` 702 (4), `extensions-engine.md` 302 (1), `extensions-platform.md` 175 (5). **Nothing is over, and nothing is close.** `command-line-tools.md` remains the fullest page at 55% of the limit, as it was before this ticket.

The ticket's expectation that this half would push a page towards the limit did not materialize: the section's 69 entries spread across six pages rather than concentrating on one, and the heaviest single entry (the 503-word Npgsql entry, #11) landed on a page with no prior content. The second half (`debt-migration-notes-look-for-d4-rest`) carries several more 300-400-word server-link and transaction entries, so `d4-transactions.md` and `d4-language.md` are the two to watch; on this half's rate both finish the section around 2,500-3,000 words.

## Checks run

- `python tools/docs-migration-notes/check_notes.py` — **0 errors**, 34 empty cells left in this section (69 - 35), every filled entry keyed and on a declared page, and **no `form` or `over` finding**. No `changed` finding either, which is the mechanical proof that no existing `Change` cell was edited and that each of the 35 new keys matches its entry.
- `python -m unittest discover -s tools/docs-migration-notes` — 7 tests, OK.
- `python tools/docs-link-check/check_links.py docs` — 521 files, 3876 links, 0 errors (unchanged).
- `python tools/docs-size-check/check_size.py` — 23 files, 0 over the limit (unchanged; the record itself is not in that set).
- `dotnet build Dataphor.slnx` — 0 errors, 204 warnings, all pre-existing. No C# changed; run only because the project rule asks for a build every stage.
- No .NET tests were run and none were added: the change is one Markdown table column and one data file, with no behaviour to characterize. The scripts' own unittests cover the tooling and already pass.
- `git diff --numstat` confirms 35/35 on the record and 35/0 on `pages.tsv`, and the record is still CRLF with no byte-order mark, `pages.tsv` still LF. (Git warns that `pages.tsv`'s LF will become CRLF next time it touches the file; that is the file's pre-existing state under `.gitattributes`, not something this ticket introduced.)

## What a reviewer should actually check

The scripts cannot judge whether a cell holds the *right* terms or whether an entry is on the *right* page. Those are the two things worth a reader's time, and these are the calls that are least obvious.

**Terms confirmed out of git history or the parked source, not out of the entry's own prose.** The record's cross-check (the snippet in `tools/docs-migration-notes/README.md`) lists 15 rows whose cell names a term the row does not. Every one was confirmed to be a real string before it was written:

- Entry 7 (removed devices): `CacheConnection.`, `CacheSQLDevice.` and `OracleConnection.OracleConnection` come from the deleted `Register.cs` files, read at the commit before `f364de04` deleted them. `DataDirect` comes from that library's unusual registration, which used a fully-qualified .NET name as the D4 class name (`Alphora.Dataphor.DAE.Connection.DataDirect.Oracle.OracleConnection,…`), so `DataDirect` is a literal substring of what an application would contain. `MySQL`, `DB2`, `Linter` and `Fastore` are deliberately written as the shortest distinctive prefix rather than as ten full class names: grepping `MySQL` finds both `MySQLDevice.MySQLDevice` and `MySQLConnection.MySQLConnection`.
- Entry 8 (parked devices): `MSOracleConnection.OracleConnection`, `OracleDevice.`, `ADOConnection.ADOConnection`, `SASDevice.` come from `GetClasses()` in `legacy/libraries/*/Source/Register.cs`.
- Entries 12-14 lead with `MSSQLDevice.MSSQLDevice` and entries 10-11 with `PostgreSQLDevice.PostgreSQLDevice`, per the ticket's instruction not to lead a device entry with the driver's CLR name. The CLR names (`Microsoft.Data.SqlClient`, `Npgsql`) were deliberately left out of these cells: they belong to an extension's project file, and the record's `extensions-platform.md` entries carry them.
- Entries 26-27: `libraries.libraryreference`, `name="System"` and `files.filereference` are the element and attribute spellings a `.d4l` really contains, read from `libraries/PGSQLDevice/PGSQLDevice.d4l`.
- Entries 17, 29: `ScriptCatalog()` and `ScriptDropCatalog()` are D4 operators (`src/engine/DAE/Schema/SystemCatalog.d4:524,533`). Note that the third name the entry quotes, `ScriptObject`, is **not** a D4 operator — it is a C# method on the catalog device session — so it is not in the cell.
- Entries 23-24: `AddUserToRole`, `DropRole`, `BeginApplicationTransaction` and `JoinApplicationTransaction` are D4 operators (same file, lines 704, 701, 786-788).
- Entry 20 was first written with `BeginTransaction("Browse")` and that was taken back out: the isolation-level overload exists (`System.BeginTransaction(const AIsolationLevel : System.String)`) but **no D4 in this tree calls it that way**, so it was a plausible-looking literal rather than an observed one, which is the failure the README warns about. The cell now names `SetDefaultIsolationLevel("Browse")`, which is observed verbatim in `tests/libraries/TestFramework.Coverage.Base/Documents/Logic.d4:33`, plus the two bare operator names.

**Page calls that another reader could reasonably decide differently.** Each is defensible; none is obvious.

- **Entry 18, error 130103, is on `d4-language.md`** and not on `catalog-and-libraries.md`, where the rest of the catalog-store entries sit — on the ticket's rule that "an error code an application's handler tests is `d4-language.md`". The consequence is that a reader grepping `BusyTimeout` now gets hits on three pages (`deployment-and-hosting.md` from the platform half, `catalog-and-libraries.md` from entry 19, `d4-language.md` from entry 18). That is what the root index is for, but it is the most arguable split in this half.
- **Entry 25 (in-memory device under concurrent access) is on `d4-transactions.md`, entry 34 (in-memory device serving a narrowed statement from an index) is on `d4-language.md`** — the two in-memory-device entries are split. The reasoning: 25's lasting advice is isolation-level advice ("keep data that needs transactions isolated on SQL Server or PostgreSQL"), while 34 is about how a D4 statement performs. `devices-and-connections.md` was rejected for both because its declared scope is the back-end devices and "what reaches a back end differently", and the in-memory device has no back end. A reviewer who thinks `System.MemoryDevice` is a `create device` class name and so belongs on `devices-and-connections.md` would be applying the ticket's other rule; both readings are available.
- **Entries 32 and 33 are a pair split across two pages** — `drop`/`alter server` ending a connection on `d4-language.md`, the rollback of `alter server` on `d4-transactions.md` — on the entries' own framing (33 opens "A transaction that rolls back an `alter server`…"). Their term lists overlap heavily, so a reader grepping `alter server` reads both pages.
- **Entry 6 (FHIR, CQF, PHINVADS) is on `d4-language.md`** as D4 class names the shipped libraries register, not on `catalog-and-libraries.md` as unregisterable libraries, and not on `devices-and-connections.md` even though two of the three parked libraries register a device class. The entry's own "What to do" is "check scripts for `class "FHIR…"` references", which is a D4 class name.
- **Entry 30 is the only one of the 35 on `extensions-engine.md`**, because its own text says "Nothing for an application, a library or a catalog script" and the only affected artifact is C# that walks a parse tree. Its sibling entry 31, which does affect catalog scripts, stayed on `d4-language.md` as emitted D4.

**The prefix annotation is new in this half.** Three cells (entries 6, 7, 8) end with `(class-name prefixes)` outside the backticks, so a reader greps `FHIR.` as a prefix rather than as a whole class name. Nothing in the README prescribes a spelling for this and no earlier cell needed one; if the reviewer prefers a different wording it should be settled now, because the next three back-fill tickets will meet the same case.

## Known gaps

- **Entry 1's cell holds one term.** `Connection.SQLCEConnection` is the only string an application would contain; `System.Data.SqlServerCe` was left out as a product-side name the README tells us not to prefer. One honest term beats three padded ones, but it is the thinnest cell in the half.
- **Entry 35 has no term for the construct the entry is actually about.** A table assignment is `MyTable := <expression>`, and `:=` over a table variable is not greppable, so the cell names the three expression shapes and the non-deterministic operators instead (`redefine`, `GetNextGenerator`, `Random`, `DAE.IsDeterministic = "false"`). A reader whose script assigns a non-deterministic expression to a table variable will match on the operator, not on the assignment. The alternative was the `nothing literal` form, which would have been worse.
- **Two cells carry a noisy term knowingly.** Entry 20 names `BeginTransaction` and `RollbackTransaction`, which nearly every D4 library contains; entry 23 names `revoke`. Both entries' "What to do" is "nothing, unless …", so a false positive costs a reader one entry read.
- **Entry 34's `return 1 by` is a quota-expression fragment**, not a name. It is observed in the entry's own measured loop and is the only greppable shape for "a statement that narrows a memory-device table in an order", but it is the least name-like term in the half.
- **The `nothing literal` wording of entries 19 and 30 carries no backticks**, matching the sixteen existing cells of that form in the platform half. `check_notes.py` accepts a mixed cell, so a reviewer who wants `for` and `try ... commit` quoted inside entry 30's sentence can have that.
