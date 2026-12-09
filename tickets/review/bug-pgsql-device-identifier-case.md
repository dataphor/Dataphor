description: Asking Dataphor to adopt one named table from a PostgreSQL database used to silently find nothing when the table's name had capital letters in it. It now looks for both spellings, so a table the device created and a table a person created by hand are both found.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What landed

All three of the PostgreSQL device's per-table reconciliation filters matched the D4 name folded to lower case, so a per-table reconciliation of a table whose native name has a capital letter in it matched nothing in any of them - silently, with no error and no table variable. The three ternaries are now one private helper, `PostgreSQLDevice.TableNameFilter(columnName, tableVar)`, which matches either of the two spellings this device deals in: the name as `ToSQLIdentifier` returns it, and that name folded with `ToLowerInvariant`. A name already folded collapses to a plain equality; otherwise it emits `and <column> in ('<name>', '<folded>')`.

Four files:

- `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs` - the helper, placed between `InternalCreateEmitter` and `GetDeviceTablesExpression`, plus the three call sites passing `table_name`, `tc.relname` and `tc.table_name`. The three `tableVar == null` ternaries are gone into it. The `NOTE:` about a case-variant sibling being adopted alongside is the third `<para>` of the helper's remarks.
- `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` - the new live case, the generalized drop helper, and two stale comments corrected.
- `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md` - one new entry; the page is at 2,147 of its 4,000 words.
- `tools/docs-migration-notes/pages.tsv` - the entry's assignment line (key `ad69cad2c638`).

Left alone deliberately, both already correct for their own recorded reasons: `src/engine/Store.PGSQL/PGSQLStoreConnection.cs` (its tables are created unquoted, so `pg_tables` holds the folded name) and `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs` (its per-table filter never folded).

### Tests

One test added: `LivePGSQLDeviceTest.TheDeviceReconcilesATableWhoseNameHasCapitalLetters`. It creates `"MixedCaseTest" ("ID" integer not null primary key, "Note" varchar(20))` through `SQLDevice.SQLExecute` with every identifier quoted, reconciles that one table by its native name, and asserts the columns by `Storage.Name` and then the key: exactly one key, no `Storage.IsImposedKey` tag, one column, that column being the one `ID` reconciled to. That single key assertion covers both halves of the fix, which was measured rather than assumed - see below.

No test for the foreign-keys filter, by design and stated in the case's remarks: `SQLDevice.GetDeviceForeignKeys` builds a reference only where both the source and the target table are in the device catalog, and a per-table reconciliation puts one table there, so no foreign key but a self-reference can reconcile on this path whatever the case of the name. That is a pre-existing property of the shared code.

Also changed in the fixture, both mechanical:

- `DropTheUnboundedTable()` became `DropTheTable(string nativeTableName)`, and the `drop table if exists` it emits now quotes the name - unquoted, a mixed-case name folds and the drop silently drops nothing, leaving the table for the next run to adopt.
- Two comments that had gone stale: `UnboundedTableName`'s summary no longer says the query matches only the folded name, and the remarks of `TheDeviceReconcilesAColumnWithNoDeclaredLength` no longer call the reconciled D4 name an open question owned by this ticket (it is the native name as PostgreSQL holds it, schema-qualified).

### Measured, against a live server

PostgreSQL 16.2, a throwaway trust-auth cluster from the installed binaries on port 15460, `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15460;Username=postgres;Password='`. Three runs, all of `dotnet test tests/DAE.Server.Tests --no-build`:

| Tree | Filter | Result |
|---|---|---|
| HEAD (`7c8c637a`) plus the test file only, in a scratchpad worktree | `FullyQualifiedName~LivePGSQLDeviceTest.TheDeviceReconcilesATableWhoseNameHasCapitalLetters` | **Failed**: *the device did not reconcile MixedCaseTest into the catalog at all* |
| the same worktree with **only** the tables filter unfolded | the same | **Failed**: *the table's primary key did not reconcile, so the engine imposed key { ID, Note } instead* |
| this tree, whole fix | `FullyQualifiedName~LivePGSQLDeviceTest\|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests` | **11 passed, 1 skipped**, 30 s |

The middle row is the one worth having: it proves the key assertion is load-bearing rather than incidental, and that the indexes filter had to change with the tables filter or the table reconciles with an imposed key over every column instead of its own primary key. The worktree was removed and `git worktree prune` run; the cluster was stopped.

The one skipped test is `TheDeviceCoverageCorpusRunsAgainstTheServer`, which ends in `Assert.Warn` by design when the corpus roll-up matches its recorded known-failure families - here the single `bug-pgsql-device-time-is-timestamp` family. That is this fixture's normal green, not a new failure. `dotnet build Dataphor.slnx` is clean (0 errors, 203 warnings, all pre-existing).

### What a reviewer should look at

- **The two-spelling choice is a judgement, not a derivation.** `in ('<name>', '<folded>')` matches what this device writes and what PostgreSQL does to an unquoted name someone else wrote, and nothing else. A quoted all-upper-case table (`"INVOICES"`) is still unmatched by a D4 name of `Invoices`; the route for that is a `Storage.Name` tag, which this change makes work for the first time. A fully case-insensitive comparison was rejected because it would also adopt `invOICes` and would adopt every case-variant of one name at once. If the reviewer thinks a deployment is more likely to hold `"INVOICES"` than to hold `invOICes`, that is the argument to reopen.
- **Two tables differing only in case both get adopted.** Measured, recorded as a `NOTE:` at the helper rather than filed: with `"CasePair"` and `casepair` both present, reconciling either adopts both, as two table variables each carrying its own `Storage.Name`. Nothing is lost and no error is raised, so it is a surprise rather than a defect - but it is a behaviour change a deployment can see, and the migration-note entry says so.
- **Two sentences elsewhere on the migration-notes page are now stale, and I left them.** The `four more column types` entry ends *no reconciliation against a live PostgreSQL server has been run*, and the `text column adopted` entry ends *the PostgreSQL half has a test case that needs a live server and has not yet been run against one*. Both are now false - that case ran and passed here, and the fixture's reconciliation cases run in CI, which sets `DATAPHOR_TEST_PGSQL` from a PostgreSQL service. I did not edit landed entries belonging to other tickets; if the reviewer wants them corrected, it is a two-clause edit on that page.
- **Nothing escapes a `Storage.Name` tag's value** before it is interpolated into these filters, as nothing did before - the ticket put that out of scope and the helper does not change it.
- Source hygiene held: both edited `.cs` files are still UTF-8 with a byte-order mark, CRLF throughout and ASCII-only; the helper's signature is space-indented and its body tab-indented, matching its neighbours.
- `python tools/docs-migration-notes/check_notes.py` → 288 entries on 24 pages, 0 errors. `python tools/docs-size-check/check_size.py` → 48 files, 0 over the limit.
