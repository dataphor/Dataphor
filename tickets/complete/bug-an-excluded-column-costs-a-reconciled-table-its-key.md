description: When Dataphor takes over a table that already exists in a database and has to leave one of its columns out, it used to throw away the table's uniqueness rule and invent a different one, silently, so rows went missing. It now says what it left out and refuses the table instead of inventing a rule that is not true of the data.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLException.cs, libraries/SQLDevice/Source/SQLException.resx, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md, docs/users-guide/dataphor-service.md, docs/architecture/devices.md, docs/reference/tags.md, docs/migration-notes.md, docs/README.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
----
## What landed

Three changes in `libraries/SQLDevice/Source/SQLDevice.cs`, which both SQL devices share, plus one new error code and two live test cases.

**The dropped index is reported.** `GetDeviceIndexes` reads each table's indexes and drops one that names something the table variable has no column for. That was silent. New `ReportExcludedIndex` writes a warning to the instance log and a tag to the table variable, with a tag per kind so the two cases are distinguishable: `Storage.ExcludedKeys` for a unique index, `Storage.ExcludedOrders` for a non-unique one, entries `<index name> (<name>)` accumulated the way `Storage.ExcludedColumns`' are.

**No key is imposed where an excluded column cost the table its only unique index.** The loop in `GetDeviceCatalog` that puts a generated `Storage.IsImposedKey` key over every non-deferred column now skips such a table variable. The condition is `SQLDevice.ExcludedColumnCostTheTableItsKey`: both `Storage.ExcludedColumns` and `Storage.ExcludedKeys` set. The imposed key is sound only because it covers the whole table and `SQLRetrieve` adds `distinct` to make it true, so over the columns an exclusion leaves behind it is a key over a projection and the `distinct` hides rows that differ.

**Such a table is refused, one table at a time.** New `SQLDevice.CreateDeviceTableInServer` override raises before calling the base when the table variable has no keys. That is the adopt path and it sits inside `Device.Reconcile`'s per-object `try`/`catch`, so the refusal is one error row of `Reconcile`'s list and every other table on the device adopts as before. Not in `CheckSupported`: `Compiler.CompileCreateTableStatement` calls that with a base table variable whose keys have deliberately not been compiled yet, so a guard there would refuse every `create table ... in <device>`.

**Error code 126126**, `SQLException.Codes.CannotAdoptKeylessTable`: *Device "{0}" cannot adopt table "{1}" because it has no key the device can hold: {2}*, where {2} is the `Storage.ExcludedKeys` value. No existing code moved.

**Documentation.** A migration-notes entry on `devices-and-connections/adopting-an-existing-schema.md`, which first had to be cut: it reached 4,018 words with the entry added, 18 over the 4,000-word gate, so three entries about which PostgreSQL column *type* an existing column arrives as moved verbatim onto a new sibling child, `devices-and-connections/column-types-a-device-adopts.md`. Both migration-note indexes link the child and `tools/docs-migration-notes/README.md` records the cut. Beside that: the `boolean` passage of the users guide and `docs/architecture/devices.md` say what is refused and why, and `docs/reference/tags.md` gains `ExcludedKeys` and `ExcludedOrders` sections.

## Review findings

The implement-stage diff is `ticket(implement): bug-an-excluded-column-costs-a-reconciled-table-its-key`. Read before the handoff summary, then checked against the code it touches and against a live PostgreSQL 16.2 server.

### Found and fixed in this pass

**A unique index the device could not carry for a reason other than an excluded column refused the table too - a regression the implement stage introduced.** The no-imposed-key decision was gated on `Storage.ExcludedKeys` alone, which says only that a unique index was dropped. An index is also dropped when it names something that is not a column of the table at all: measured with the PostgreSQL device's own catalog query, PostgreSQL reports an index over an expression - `create unique index exprkey_lower on exprkey (lower(note))` - as naming a column called `lower`, and no table has one. Such a table has lost no column, so the imposed key over every column is sound and the table read correctly before this ticket; with the gate as written it was refused outright, and an application naming it got *Unknown identifier*. Reproduced end to end against PostgreSQL 16.2 through the live device fixture, which failed with error 126126 before the fix and passes after it.

The fix is the condition, not the report: `ExcludedColumnCostTheTableItsKey` now requires `Storage.ExcludedColumns` as well, which is what the imposed key's soundness actually turns on, and the long *why* moved off the loop into that method's own documentation. The index is still reported as dropped, because it still is; the log warning and the tag documentation no longer call the name an excluded column, since it may be an expression. `docs/architecture/devices.md`, `docs/reference/tags.md` and the tag list at the head of `SQLDevice.cs` were narrowed to match. The migration-notes entry needed no change - it describes the excluded-column case throughout and already says that a table with no unique index of its own is untouched - so no entry was re-keyed.

**The page split left two stale scope statements behind.** `devices-and-connections/adopting-an-existing-schema.md` still advertised "which columns reach the table variable, as what D4 type" after those entries moved to the new sibling, and the children table in `tools/docs-migration-notes/README.md` still described it the same way, which is how the next writer puts an entry on the wrong page. The parent child page's own scope line now says what it keeps and points at the sibling for the rest.

**`tools/docs-migration-notes/README.md` contradicted itself about one word count.** Its narrative said `devices-and-connections.md` stands at 3,870 words, measured 2026-12-09; its own earlier NOTE said exactly 4,000, measured 2026-12-10. Re-measured 2026-12-11 with `wc -w`: 4,000. The implement stage rewrote the 3,870 sentence without reconciling it. Both now say 4,000, and the NOTE's child count went from three to four.

**A gap in the shipped user guide, about a defect the change does not cover.** The `boolean` passage of `docs/users-guide/dataphor-service.md` said the column is left out "so that the rest of the table works". For one shape it does not: see the arm filed below. One paragraph there now names that shape, what it costs, and the same casting-view remedy.

### Found and filed

**A table with an excluded column and no unique index of its own still adopts with a key that is false of the data**, hiding a row from every read, with no dropped index for the refusal to fire on. Same code site, same unsoundness and same three options as the deferred-column arm already parked for the owner, so it was appended as a second arm to `tickets/blocked/device-adopted-key-leaves-out-deferred-columns.md` rather than filed as a new ticket, and that ticket's description now covers both. Measured through the live device fixture on PostgreSQL 16.2: `nouniquetest (id integer not null, ok boolean not null, note varchar(10))` holding `(1, false, 'a')` and `(1, true, 'a')` adopts with `Storage.ExcludedColumns = "ok boolean"`, no `Storage.ExcludedKeys`, `key { id, note }` tagged `Storage.IsImposedKey`, and reads **one** of its two rows. Fixing it is one word of `ExcludedColumnCostTheTableItsKey` - testing `Storage.ExcludedColumns` alone - but it refuses a shape of table that has adopted in every release so far, which is a compatibility decision for a human and not a review's to make. The method's documentation says so at the site.

### Checked and sound

- **The error list reaches a user on the explicit path, and nothing worse than before on the others.** `Reconcile`'s operator node turns the list into its result table, which is what the test asserts. `CheckReconcile`, the automatic path, rethrows the first error. `Engine.StartDevice`'s startup-mode reconciliation discards the list entirely - but that is pre-existing and applies to every reconciliation error, and the change adds log warnings where there were none, so that path is strictly better informed than before. The users guide says the log carries the same report, so a reader in startup mode has the answer.
- **The refusal cannot reach a table variable the catalog already holds.** `Device.Reconcile` calls `CreateTable` only where the server catalog has no entry for the name, or has one with a null library; an already-adopted table variable goes to `ReconcileTable`, which `ReconcileDeviceTableToServer` calls with `ReconcileOptions.None`. So the handoff's claim that a table variable an earlier release adopted keeps its invented key holds, as does the `Storage.IsImposedKey` guard on `ShouldDropKeys` behind it.
- **The report fires once per index, not once per missing column.** `shouldIncludeIndex` is reset to `true` at each new index and at each new table in `GetDeviceIndexes`, and both `else` arms report behind it.
- **`MetaData` is never null on a table variable at these sites**: `GetDeviceTables` assigns one before any column row is read.
- **The SQL Server device has no equivalent of the expression-index exposure.** Its catalog queries join through `syscolumns`/`sys.columns`, so an index names a real column of the table; a computed column of an unmapped type would be an excluded column, which is the case the refusal is for.
- **`Keys.Count == 0` is the right test in `CreateDeviceTableInServer`**, rather than the tag: it is the actual precondition - a keyless base table variable crashes the engine (`debt-a-keyless-table-variable-crashes-the-engine`) - and after `GetDeviceCatalog` it holds exactly for the tables the gate skipped. The fallback text for a missing tag stays as a defensive default for a custom device subclass.
- **The migration-note split is the right three entries.** The three that moved are the ones about which column type an existing column arrives as; the ones left on the parent are about which tables are found, which adopt and with what key, and declared length. `page_is_declared` in `check_notes.py` does accept exactly one level of nesting, so the child had to be a fourth child of the grandparent, as the handoff says.
- **Both ticket slugs the new comments name exist on the board**: `debt-a-keyless-table-variable-crashes-the-engine` in `backlog/` and `device-adopted-key-leaves-out-deferred-columns` in `blocked/`.
- **The two referenced measurements in the handoff that were not re-run** - automatic-mode adoption, and the SQL Server device against a live server for the refusal itself - were left as the handoff recorded them. Automatic mode would surface any reconciliation error the same way before and after this change, so nothing about it is a regression of this diff; the SQL Server device shares the code and `MSSQLVersionMatrixTest`'s own reconciliation cases pass.

### Noticed and not acted on

- **`libraries/SQLDevice/Source/SQLDevice.cs` is 6,124 lines** (`wc -l`), of which this ticket added about 140. No open ticket claims a split of it (`grep -rl` over the board), and nothing was parked: the file was already this size before the ticket, the size serves no current-release anchor, and splitting the one file both SQL devices derive from is a compatibility-adjacent refactor that needs its own decision rather than a `NOTE:` in passing.
- **`ReportExcludedColumn` and `ReportExcludedIndex` repeat the two lines that accumulate a comma-separated entry into a tag.** Weighed and left: two call sites, and the subtlety each one documents differs. Extracting it would move the comments away from what they explain for no reduction in what a reader has to hold.
- **`docs/architecture/devices.md` is at 1,452 of its 1,500 words** after this pass, down from 1,430 before it. Forty-eight words of headroom: the next ticket adding architecture text about devices has to split the page. This is the handoff's own warning, measured again.
- **`ReportExcludedIndex` names only the first missing name of a dropped index.** Left as the implement stage decided; the index is lost whole however many of its names are missing, and the excluded columns are each in the log.
- No tripwire was parked as a new `NOTE:` comment. The one the implement stage left on the key-imposing loop, about the imposed key leaving out `Storage.Deferred` columns, is still there and still accurate, and the new `ExcludedColumnCostTheTableItsKey` documentation carries the second arm beside it.

### Tests

The implement stage's one case was kept: `LivePGSQLDeviceTest.TheDeviceRefusesATableWhoseOnlyKeyNamesAnExcludedColumn`, which asserts that `Reconcile` reports exactly one error, that it names the index and the excluded column, and that nothing was adopted. It earns its runtime - it is the ticket's reproduction at the lowest layer that has one, there being no offline device-reconciliation harness yet (`debt-offline-device-reconciliation-tests`).

One case was added, `TheDeviceAdoptsATableWhoseOnlyUniqueIndexIsOverAnExpression`, as the reproduction of the regression above: a table whose only unique index is over `lower(note)` adopts, keeps the one imposed key, carries `Storage.ExcludedKeys` naming the index it could not carry, and reads both of its rows. It fails with error 126126 on the implement-stage code and passes on this one.

No other test was added, and none was cut.

### Tests run

Build first: `dotnet build Dataphor.slnx` - 0 errors, 203 warnings, all pre-existing.

One set, one ring wider than the implement stage's and run once, against a throwaway PostgreSQL 16.2 cluster on port 15433 and SQL Server 2016 LocalDB:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~DeferredDeviceStopTest|FullyQualifiedName~MemoryDeviceConcurrencyTest|FullyQualifiedName~MSSQLTextParameterTest"
```

129 passed, 2 skipped, 4 minutes 8 seconds. The two skips are the device-coverage corpus roll-ups, which end in `Assert.Warn` when every recorded failure family matched and which NUnit reports as skipped; that is their pass. The reconciliation fixtures of both devices, the device-class-attribute fixtures and every translation golden are in that set, which is where a regression in shared reconciliation or in emitted SQL would show. No part commands: the change is confined to one device library and touches neither the build infrastructure nor the lexer, parser or compiler.

The documentation gates, all clean: `python tools/docs-size-check/check_size.py` (53 files, 0 over), `python tools/docs-migration-notes/check_notes.py` (307 entries on 27 pages, 0 errors), `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` (4,224 links, 0 errors).

No pre-existing failure surfaced; `tickets/.pre-existing-error.md` was not written.

## What is still open, elsewhere

- `device-adopted-key-leaves-out-deferred-columns` in `blocked/` now carries both arms of the imposed key's unsoundness, and is the decision that would close them.
- `bug-a-postgresql-table-with-no-key-of-its-own-cannot-be-written` in `fix/`: every write to a table variable whose key is imposed still fails on PostgreSQL, the sound cases included, because `PostgreSQLRetrieve` puts `for update` and `distinct` on the same select. Unchanged by this ticket, and the reason the casting-view remedy the documentation recommends is read-only on PostgreSQL.
- `debt-split-the-devices-and-connections-migration-notes-page` in `backlog/`: this ticket cut a *child* page, not that parent, which still stands at its whole 4,000 words.
