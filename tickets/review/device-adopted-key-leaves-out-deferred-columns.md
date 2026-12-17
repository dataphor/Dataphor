description: When Dataphor takes over a table that already exists in a database and that table has no rule saying which of its columns identify a row, Dataphor used to invent one - and the invented rule was not true of the rows it then read back, so changing one row could change another, or a row could go missing from every read. Such a table is now refused instead, with the reconciliation saying per table what it could not do and the deployment being told what to change on the server.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLException.cs, libraries/SQLDevice/Source/SQLException.resx, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices.md, docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, docs/reference/tags.md, docs/users-guide/dataphor-service.md, docs/developers-guide/storage-integration-architecture.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
----
Decided by the owner, 2026-12-17: "we do not care about being able to upgrade an existing server and especially not an existing catalog" - so refuse such a table, both arms (a table with no unique index of its own that holds a deferred column, and one that holds an excluded column), with `Reconcile` reporting the refusal per table and the proposed architecture wording added. The only cost the recommendation carried was that it refuses a table shape which adopts today, which matters only to an existing deployment.

## What the code now does

One condition and one message, in the shared SQL layer that both devices use.

`SQLDevice.GetDeviceCatalog` imposes a key over a reconciled table variable only where that key would cover the whole table. The predicate that decides it was `ExcludedColumnCostTheTableItsKey`, testing `Storage.ExcludedColumns` **and** `Storage.ExcludedKeys`; it is now `AnImposedKeyWouldCoverPartOfTheTable`, testing `Storage.ExcludedColumns` **or** the presence of a `Storage.Deferred` column. It is renamed because the old name describes neither new arm - a table of either shape may never have had a key to be cost. Nothing turns on `Storage.ExcludedKeys` any more, which is what keeps a table whose only unique index was over an expression adopting.

Where no key is imposed the table variable reaches `CreateDeviceTableInServer` with none and is refused there, as it already was for the dropped-index arm - inside `Device.Reconcile`'s per-object try/catch, so the refusal is one error row and every other table on the device adopts. The refusal now names what cost the table its key rather than the `Storage.ExcludedKeys` tag alone: `WhyTheDeviceCanHoldNoKey` builds `unique index dropped: <tag>`, `column excluded: <tag>` and `column read deferred: <native names>`, joined with `; `, listing each that applies. Error 126126 is unchanged as a code; its text now reads *because the device can give it no key that is true of the table's rows*.

A new private `DeferredColumns(TableVar)` reads each column's own `Storage.Deferred` tag - deliberately the column's and not its scalar type's, because that is the tag `SQLTableColumn` reads to decide whether a read of the column comes back as a stream, so the list is exactly the set the imposed key leaves out.

## What was measured, against PostgreSQL 16.2

A throwaway PostgreSQL 16.2 cluster on port 15432, through `LivePGSQLDeviceTest` with `DATAPHOR_TEST_PGSQL` set. Before and after were both run, the before by patching the predicate back to its old condition in place and rebuilding.

- **Deferred arm.** `create table deferredcolumnkeytest (id integer not null, bignote text)` with two rows sharing `id`. Before: `Reconcile` reported **0 errors** and the table adopted. After: one error row, *cannot adopt table "...deferredcolumnkeytest" ... column read deferred: bignote*, and no table variable in the catalog.
- **Excluded arm.** `create table boolnokeytest (id integer not null, ok boolean not null, note varchar(10))` with two rows differing only in `ok`. Before: **0 errors**, adopted. After: one error row, *... column excluded: ok boolean*, and no table variable.
- **The dropped-index arm still reports both losses.** `boolinkeytest`, the sibling ticket's table, refuses with *unique index dropped: boolinkeytest_pkey (ok); column excluded: ok boolean* - which is the new message carrying more than the old one did.
- **A view is one of these shapes, and this is the broadest consequence of the decision.** A view has no indexes for the device to read, so it always gets an imposed key. Measured by pointing the deferred case at `create view deferredcolumnkeytest as select 1 as id, cast(null as text) as bignote`: refused with the same message. So **every adopted view exposing a `text` or `bytea` column, or a column of a type the device does not map, is now refused** - which also means the casting-view remedy the documentation recommends only works if the view really casts the column to a type the device maps *and can compare*. The ticket did not anticipate this arm; it follows from the decision's own terms (a view declares no unique index of its own), and it is documented in the user's guide, the migration note and the developer's guide. **It is the thing in this change most worth a second opinion.**
- **Unaffected shapes re-measured, not assumed:** a table with no unique index and nothing excluded or deferred still adopts and takes every write (`TheDeviceWritesToATableWithNoUniqueIndexOfItsOwn`); a table whose only unique index is over an expression still adopts with the imposed key; a table with a `boolean` column *and* a primary key the device can hold still adopts with the column left out; a `text` column on a table with a primary key still reads whole.

The SQL Server device shares the code and was not run against a server - no SQL Server was configured. Its deferred types are `text`, `ntext` and `image` (`MSSQLDevice`'s catalog query), all three of which `ShouldIncludeColumn` admits, so the arm is live there too.

## Tests

Two cases added to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, both gated on `DATAPHOR_TEST_PGSQL`, each the reproduction of one arm at the lowest layer that shows it - the defect is what a real server's catalog reports, and no server-free pass sees it.

- `TheDeviceRefusesATableWithADeferredColumnAndNoKeyOfItsOwn` - that a table with no unique index of its own and a `text` column produces exactly one `Reconcile` error row naming the table and the deferred column, and no table variable.
- `TheDeviceRefusesATableWithAnExcludedColumnAndNoKeyOfItsOwn` - the same for a `boolean` column, asserting the error names `ok boolean`, the `Storage.ExcludedColumns` entry form.

Both assert on the refusal's own text as well as the error count, so neither can pass vacuously on a table that failed to reconcile for some other reason; both were confirmed to fail against the old condition. No test was added for the view arm: it is the same branch of the same predicate, and the two cases above already pin it.

## What a reviewer should weigh

- **The view consequence above.** It widens the blast radius well past "a table", and the only remedy for a view is to cast the column. If that is too wide, the narrowing available is to test `Storage.Deferred` only where the table variable came from a base table rather than a view - which the device cannot currently tell, `information_schema.columns` reporting both and the device keeping no `table_type`. That would be a new ticket, not an edit here.
- **The renamed predicate.** The decision note named `ExcludedColumnCostTheTableItsKey` as the site; the name no longer describes what it tests, so it was renamed. If the reviewer would rather the name had stayed, that is a one-line revert.
- **The message text change** to error 126126. The code is unchanged and no test asserted the old wording; the entry in the migration note says what it now reads.
- **The migration-note page split.** The new entry put `devices-and-connections/adopting-an-existing-schema.md` at 4,203 words, 203 over the 4,000-word gate, so the two entries about what key an adopted table gets and what a write to one does were moved to a new sibling child, `devices-and-connections/the-key-an-adopted-table-gets.md` (1,637 words moved; the parent is 1,650 and the child 2,683 with the new entry on it). Both indexes, `pages.tsv` (one row re-keyed, the amended one), `docs/migrating-to-4.0.md`'s `nothing literal` page list and the tool README's child table and narrative were all updated; `check_notes.py` reports 368 entries on 38 pages, 0 errors.
- **One sentence of a shipped entry was amended rather than left false.** The sibling ticket's entry said "A table with no unique index of its own is untouched - no index was dropped, so the key is imposed exactly as before"; it now says that was true of *that* change and points at the new entry below it.

## Docs

- `docs/architecture/devices.md` - the owner's wording, as the rule the refusal enforces: the imposed key is sound only because it covers the whole table and the read de-duplicates on it, and a key over fewer columns is a claim the read does not make true. The page was at 1,488 of its 1,500 words and is at 1,488 again; the paragraph's two now-closed "gaps" sentences paid for most of the new text and the PostgreSQL expression-index example was dropped from this page (it survives in the code remarks and in `docs/reference/tags.md`).
- `docs/reference/tags.md` - the rule moved from `ExcludedKeys` (where it was stated as "where an excluded column cost the table its only unique index") to `ExcludedColumns`, with a pointer from `Deferred`.
- `docs/users-guide/dataphor-service.md` - both devices' adoption sections: what is refused, why, the two remedies, and that a view needs the cast.
- `docs/developers-guide/storage-integration-architecture.md` - the exception to "a column left out is not an error: the import proceeds".
- `docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md` - the new entry, `Look for` naming `126126`, `Storage.IsImposedKey`, `Storage.Deferred` and `Storage.ExcludedColumns`, which is how a deployment finds the table variables at risk in a scripted catalog.

## Commands run

```
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "Name=TheDeviceRefusesATableWithADeferredColumnAndNoKeyOfItsOwn|Name=TheDeviceRefusesATableWithAnExcludedColumnAndNoKeyOfItsOwn|Name=TheDeviceRefusesATableWhoseOnlyKeyNamesAnExcludedColumn|Name=TheDeviceAdoptsATableWhoseOnlyUniqueIndexIsOverAnExpression|Name=TheDeviceWritesToATableWithNoUniqueIndexOfItsOwn|Name=TheDeviceLeavesABooleanColumnOutAndSaysSo|Name=TheDeviceReadsAWholeTextColumnAsAString|Name=TheDeviceReconcilesATableWhoseNameHasCapitalLetters|Name=TheDeviceReconcilesAColumnWithNoDeclaredLength"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~MSSQLVersionMatrixTest"
python tools/docs-size-check/check_size.py
python tools/docs-migration-notes/check_notes.py
python -m unittest discover -s tools/docs-migration-notes
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
python tools/docs-d4-check/check_quotes.py
```

9 of 9 live PostgreSQL cases passed, 82 passed and 9 skipped of the server-free device fixtures (the 9 skipped want a SQL Server), `StatementChangeCheck` reported 0 statements changed over 1,003 compared, and every documentation checker is clean. Review's wider ring is the rest of `LivePGSQLDeviceTest` - the device-coverage corpus in particular, which reconciles nothing and should be untouched - and `tests/UI.Tests` was not run and has no path into this.

No pre-existing failure was met.
