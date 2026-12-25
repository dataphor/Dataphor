description: Updating or deleting a row in a SQL Server or PostgreSQL table did nothing, and reported no error, when one of the row's key columns had no value; reading a large value from such a row failed. Both are corrected and need a review.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceNilKeyProbe.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A SQL device could not find a row again when its key had a nil in it

The SQL devices find a row again with `column = @P` for each column of the clustering key, and passed a null parameter where the row had no value. In SQL nothing equals null, so the statement found no row.

## What changed

All in `libraries/SQLDevice/Source/SQLDevice.cs`:

- New `SQLDevice.AddKeyColumnCondition` (internal). It adds one key column to a condition: `column = @P` and its parameter where the row has a value, `column is null` and no parameter where it has none.
- `InternalUpdateRow`, `InternalDeleteRow` and `SQLTable.GetDeferredStatement` use it in place of the three copies of that loop. A row whose key has every value should get the statement and the parameter names it got before. The deferred read no longer calls `ToLiteral` over an absent value when `UseParametersForCursors` is off.

Also K81 in the known-defects record, a migration note on *The key an adopted table gets* with its `pages.tsv` line and a sentence in that page's introduction, and the case counts of the two live fixtures in `AGENTS.md` (28 and 37, read from `--list-tests` and from the attributes).

## Tests added

`ARowWhoseKeyHasANilIsFoundAgain`, one `[Test]` in `LiveDeviceTest` and one in `LivePGSQLDeviceTest`. Both use the new `DeviceNilKeyProbe`, which makes 13 changes and reads to a table on the device and to the same table in `System.Temp`, and compares the rows:

- update and delete, of one row and of every row, over `key { A, B }` with `B` nilable, beside a row that differs only in having a value there
- an update that gives the key column a value, and one that takes it away
- an update and a delete through a cursor
- a key of one nilable `String`; a key of `Guid`, `Boolean` and `DateTime` with two nils at once (update and delete)
- an update beside a deferred column, and `Length` of a deferred `Binary`

With the original `SQLDevice.cs` all 13 disagreed with the engine, on SQL Server 2016 LocalDB and on PostgreSQL 16.2. With the correction none does.

## What was run

`dotnet build Dataphor.slnx` (Debug), no errors. Then, each with `dotnet test tests/DAE.Server.Tests --no-build --filter`:

- `FullyQualifiedName~.LiveDeviceTest.` with `DATAPHOR_TEST_MSSQL` on LocalDB: 27 passed, 1 skipped.
- `FullyQualifiedName~.LivePGSQLDeviceTest.` with `DATAPHOR_TEST_PGSQL` on a throwaway PostgreSQL 16 cluster: 36 passed, 1 skipped. The skip in each is the corpus case, which reports its recorded failures as a warning.
- `FullyQualifiedName~DeviceTranslationGoldenTests`: 16 passed.
- `check_notes.py`, `check_size.py`, `check_paths.py` and the documentation link check: no findings.

By hand, in a copy outside the tree: the new case on both servers with `UseParametersForCursors` off in both devices. It passed.

## Known gaps

- **PostgreSQL: a change can now reach more than one row.** A PostgreSQL unique index lets several rows hold the same values and a null, and the device adopts it as a key. A change to one of those rows used to do nothing and now changes them all. `bug-a-unique-index-that-allows-repeated-nulls-is-adopted-as-a-key`, in `plan/`, owns the cause and should land before a release; the migration note warns about it.
- No test holds the text of the generated `update` and `delete`. The translation goldens leave both out, because the recording connection cannot answer the read in front of them. That the statement for a key with every value is unchanged was judged from the code, and by the live fixtures passing.
- No new case changes a row of an *adopted* table that holds a null. The fix stage measured that by hand; `TheDeviceWritesToATableWithNoUniqueIndexOfItsOwn` covers such a table without a null.
- Form edits go through an application transaction, which has its own fault with these rows: `bug-an-application-transaction-leaves-out-rows-whose-key-has-a-nil`.
- A statement by key that changes no row still reports nothing. Whether it should is a separate question, because it would also change what happens when another session has deleted the row.

## For anyone adding a case to the probe

- A cursor without the `searchable` capability goes back to its start after a change (`TableValue.OptimisticRefresh`). A `while LCursor.Next() do LCursor.Update(...)` over one never ends, for any table. The probe changes one row and does not loop.
- A table created in D4 reads a `Binary` column inline unless the column carries `Storage.Deferred`. Without the tag the deferred case passes with or without the correction.
